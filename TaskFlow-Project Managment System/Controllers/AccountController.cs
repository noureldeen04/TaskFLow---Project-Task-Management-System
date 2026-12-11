using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Models.Enums;
using TaskFlow_Project_Managment_System.Models.ViewModels;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow_Project_Managment_System.Controllers;

public sealed class AccountController(
    UserManager<User> userManager,
    SignInManager<User> signInManager,
    WorkFlowContext db,
    IDataProtectionProvider protectionProvider,
    EmailOtpService emailOtpService,
    PasswordRecoveryService passwordRecoveryService,
    OtpRequestRateLimiter otpRateLimiter,
    WorkspaceAccessService workspaceAccess,
    WorkspaceInvitationService invitations,
    SystemSettingsService systemSettings,
    IWebHostEnvironment environment,
    ILogger<AccountController> logger) : Controller
{
    private const string DuplicateEmailMessage =
        "An account with this email address already exists. Sign in, reset your password, or request a new verification code if the address has not been verified yet.";
    private const string InvalidCodeMessage =
        "That code is not valid or has expired. Request a new code if needed.";
    private const string PendingRecoveryCookieName = "TaskFlow.RecoveryEmail";
    private const string RecoveryAuthorizationCookieName = "TaskFlow.RecoveryAuthorization";
    private const string GenericRecoveryRequestMessage =
        "If an account exists for that address, TaskFlow may send a 6-digit recovery code. If it does not arrive, wait a minute and try again.";
    private const string GenericRecoveryResendMessage =
        "If this address is eligible for password recovery, TaskFlow may send a new 6-digit code. If it does not arrive, wait a minute and try again.";
    private const string RecoveryStartAgainMessage = "Request a new password recovery code to continue.";
    private const string RecoveryCookiePath = "/Account";
    private readonly IDataProtector _verifyTicketProtector = protectionProvider.CreateProtector("TaskFlow.EmailOtpTicket.v1");
    private readonly IDataProtector _pendingRecoveryProtector = protectionProvider.CreateProtector("TaskFlow.PasswordRecovery.PendingEmail.v1");
    private readonly IDataProtector _recoveryAuthorizationProtector = protectionProvider.CreateProtector("TaskFlow.PasswordRecovery.Authorization.v1");
    private static readonly TimeSpan VerifyTicketLifetime = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan PendingRecoveryLifetime = TimeSpan.FromMinutes(30);

    private string? InvitationToken => Request.Cookies[WorkspaceInvitationService.ContinuationCookie];

    private IActionResult ReviewInvitation() =>
        RedirectToAction(nameof(WorkSpaceController.Invitation), "WorkSpace");

    [AllowAnonymous, HttpGet]
    public async Task<IActionResult> InvitationAccess()
    {
        var invitation = await invitations.FindPendingAsync(InvitationToken, HttpContext.RequestAborted);
        if (invitation is null || User.Identity?.IsAuthenticated == true) return ReviewInvitation();

        var account = await FindUserByEmailAsync(invitation.Email);
        if (account is { EmailConfirmed: false }) return ResumeInvitedVerification(invitation.Email);
        return RedirectToAction(account is null ? nameof(Register) : nameof(Login), new { invited = true });
    }

    [AllowAnonymous, HttpGet]
    public async Task<IActionResult> Register(string? invitationToken = null, bool invited = false)
    {
        if (!string.IsNullOrWhiteSpace(invitationToken))
            return RedirectToAction(nameof(WorkSpaceController.OpenInvitation), "WorkSpace", new { token = invitationToken });
        if (User.Identity?.IsAuthenticated == true)
            return await RedirectAuthenticatedUserAsync();
        if (!invited && InvitationToken is null)
            return (await systemSettings.GetAsync()).AllowPublicRegistration ? View(new RegisterViewModel()) : View("RegistrationClosed");

        var invitation = await invitations.FindPendingAsync(InvitationToken, HttpContext.RequestAborted);
        if (invitation is null) return ReviewInvitation();
        var account = await FindUserByEmailAsync(invitation.Email);
        if (account is { EmailConfirmed: false }) return ResumeInvitedVerification(invitation.Email);
        if (account is not null)
            return RedirectToAction(nameof(Login), new { invited = true });
        return View(new RegisterViewModel { Email = invitation.Email, Invited = true });
    }

    [AllowAnonymous, HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(RegisterViewModel model)
    {
        model.Email = model.Email?.Trim() ?? string.Empty;
        model.FullName = model.FullName?.Trim() ?? string.Empty;

        if (model.Invited || InvitationToken is not null)
        {
            var invitation = await invitations.FindPendingAsync(InvitationToken, HttpContext.RequestAborted);
            if (invitation is null || User.Identity?.IsAuthenticated == true) return ReviewInvitation();
            model.Invited = true;
            BindInvitedEmail(model.Email, invitation.Email);
            model.Email = invitation.Email;
        }
        else if (!(await systemSettings.GetAsync()).AllowPublicRegistration)
        {
            // Sign-ups are closed: only people with a workspace invitation can create an account.
            return View("RegistrationClosed");
        }

        if (!ModelState.IsValid) return View(model);

        if (!IsOtpRequestAllowed())
        {
            ModelState.AddModelError(string.Empty, "Too many verification requests. Please try again later.");
            return View(model);
        }

        // Check the stored email as well as Identity's normalized-email validator. Older users may
        // not have NormalizedEmail populated yet.
        if (await FindUserByEmailAsync(model.Email) is not null)
            return DuplicateEmail(model);

        var user = new User
        {
            UserName = model.Email,
            Email = model.Email,
            FullName = model.FullName,
            EmailConfirmed = false
        };
        var registrationRole = model.Invited ? SystemRoles.User : SystemRoles.Owner;
        var createResult = await CreateRegisteredUserAsync(user, model.Password, registrationRole);
        if (!createResult.Succeeded)
        {
            if (createResult.Errors.Any(error => error.Code is "DuplicateEmail" or "DuplicateUserName"))
                return DuplicateEmail(model);

            foreach (var error in createResult.Errors) ModelState.AddModelError(string.Empty, error.Description);
            return View(model);
        }

        await RequestRegistrationCodeSafeAsync(user);

        TempData["StatusMessage"] = "Account created. Enter the 6-digit code from your email to verify your address.";
        return RedirectToAction(nameof(VerifyEmail), new { ticket = CreateVerifyTicket(model.Email, model.Invited) });
    }

    private async Task<IdentityResult> CreateRegisteredUserAsync(User user, string password, string registrationRole)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        try
        {
            var result = await userManager.CreateAsync(user, password);
            if (!result.Succeeded) return result;
        }
        catch (DbUpdateException exception) when (IsUniqueConstraintViolation(exception))
        {
            // A parallel registration may have inserted the same normalized username after
            // the email lookup. Never create a duplicate account.
            return IdentityResult.Failed(userManager.ErrorDescriber.DuplicateEmail(user.Email!));
        }

        try
        {
            var assignment = await userManager.AddToRoleAsync(user, registrationRole);
            if (assignment.Succeeded)
            {
                await transaction.CommitAsync();
                return IdentityResult.Success;
            }
            logger.LogError("Registration role assignment failed with Identity errors {Codes}.",
                string.Join(", ", assignment.Errors.Select(error => error.Code)));
        }
        catch (Exception exception) when (exception is DbUpdateException or InvalidOperationException)
        {
            logger.LogError(exception, "Could not assign the default registration role.");
        }

        return IdentityResult.Failed(new IdentityError { Description = "Unable to complete registration. Please try again later." });
    }

    [AllowAnonymous, HttpGet]
    public IActionResult VerifyEmail(string? ticket)
    {
        if (!TryReadVerifyTicket(ticket, out var ticketData))
        {
            TempData["StatusMessage"] = "Request a new verification code to continue.";
            return RedirectToAction(nameof(ResendVerification));
        }

        ViewData["EmailHint"] = MaskEmail(ticketData.Email);
        return View(new VerifyEmailViewModel { Ticket = ticket! });
    }

    [AllowAnonymous, HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> VerifyEmail(VerifyEmailViewModel model)
    {
        if (!TryReadVerifyTicket(model.Ticket, out var ticketData))
        {
            TempData["StatusMessage"] = "Your verification session expired. Request a new code.";
            return RedirectToAction(nameof(ResendVerification));
        }

        ViewData["EmailHint"] = MaskEmail(ticketData.Email);
        if (!ModelState.IsValid) return View(model);

        var user = await FindUserByEmailAsync(ticketData.Email);
        if (user is null)
        {
            ModelState.AddModelError(string.Empty, InvalidCodeMessage);
            return View(model);
        }

        var outcome = await VerifyRegistrationCodeSafeAsync(user, model.Code);
        switch (outcome)
        {
            case OtpVerificationOutcome.Success:
                TempData["StatusMessage"] = "Your email has been verified. Sign in to continue.";
                return RedirectToAction(nameof(Login), new { invited = ticketData.Invited ? (bool?)true : null });
            case OtpVerificationOutcome.AlreadyConfirmed:
                TempData["StatusMessage"] = "Your email is already verified. Sign in to continue.";
                return RedirectToAction(nameof(Login), new { invited = ticketData.Invited ? (bool?)true : null });
            default:
                // Invalid, expired, exhausted and failed states deliberately produce the same
                // message so callers cannot learn how close a guess was or whether a code existed.
                ModelState.AddModelError(string.Empty, InvalidCodeMessage);
                return View(model);
        }
    }

    [AllowAnonymous, HttpGet]
    public IActionResult ResendVerification() => View(new ResendVerificationViewModel());

    [AllowAnonymous, HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ResendVerification(ResendVerificationViewModel model)
    {
        model.Email = model.Email?.Trim() ?? string.Empty;
        if (!ModelState.IsValid) return View(model);

        if (!IsOtpRequestAllowed())
        {
            ViewBag.StatusMessage = "Too many verification requests. Please try again later.";
            return View(model);
        }

        // The ticket is created for every request, whether or not the address exists, so the
        // response does not reveal account existence.
        var ticket = CreateVerifyTicket(model.Email);
        var user = await FindUserByEmailAsync(model.Email);
        if (user is not null && !user.EmailConfirmed)
            await RequestRegistrationCodeSafeAsync(user);

        TempData["StatusMessage"] = "If an unconfirmed account matches that address, TaskFlow may send a new 6-digit code. If it does not arrive, wait a minute and try again.";
        return RedirectToAction(nameof(VerifyEmail), new { ticket });
    }

    [AllowAnonymous, HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ResendCode([FromForm] string? ticket)
    {
        if (!TryReadVerifyTicket(ticket, out var ticketData))
        {
            TempData["StatusMessage"] = "Request a new verification code to continue.";
            return RedirectToAction(nameof(ResendVerification));
        }

        if (!IsOtpRequestAllowed())
        {
            TempData["StatusMessage"] = "Too many verification requests. Please try again later.";
            return RedirectToAction(nameof(VerifyEmail), new { ticket });
        }

        var user = await FindUserByEmailAsync(ticketData.Email);
        if (user is not null && !user.EmailConfirmed)
            await RequestRegistrationCodeSafeAsync(user);

        TempData["StatusMessage"] = "If this address still needs verification, TaskFlow may send a new 6-digit code. If it does not arrive, wait a minute and try again.";
        return RedirectToAction(nameof(VerifyEmail), new { ticket });
    }

    [AllowAnonymous, HttpGet]
    public async Task<IActionResult> ConfirmEmail(string? userId, string? code, string? setup)
    {
        // Legacy confirmation links no longer change state on GET. They simply hand the account
        // owner to the OTP flow; the email is not confirmed until a valid code is submitted.
        _ = code;
        _ = setup;

        var user = int.TryParse(userId, out _) ? await userManager.FindByIdAsync(userId) : null;
        if (user?.Email is null) return View("AccountLinkInvalid");

        TempData["StatusMessage"] = "This link no longer confirms your email automatically. Request a 6-digit code below to finish verifying this address.";
        return RedirectToAction(nameof(VerifyEmail), new { ticket = CreateVerifyTicket(user.Email) });
    }

    [AllowAnonymous, HttpGet]
    public async Task<IActionResult> Login(string? returnUrl = null, bool invited = false)
    {
        if (User.Identity?.IsAuthenticated == true)
            return await RedirectAuthenticatedUserAsync(returnUrl);
        if (!invited && InvitationToken is null) return View(new LoginViewModel { ReturnUrl = returnUrl });

        var invitation = await invitations.FindPendingAsync(InvitationToken, HttpContext.RequestAborted);
        if (invitation is null) return ReviewInvitation();
        var account = await FindUserByEmailAsync(invitation.Email);
        if (account is null) return RedirectToAction(nameof(Register), new { invited = true });
        if (!account.EmailConfirmed) return ResumeInvitedVerification(invitation.Email);
        return View(new LoginViewModel { Email = invitation.Email, Invited = true });
    }

    [AllowAnonymous, HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model)
    {
        if (model.Invited || InvitationToken is not null)
        {
            var invitation = await invitations.FindPendingAsync(InvitationToken, HttpContext.RequestAborted);
            if (invitation is null || User.Identity?.IsAuthenticated == true) return ReviewInvitation();
            model.Invited = true;
            BindInvitedEmail(model.Email, invitation.Email);
            model.Email = invitation.Email;
        }
        if (!ModelState.IsValid) return View(model);

        // Query by the stored email because pre-Identity rows may not have NormalizedEmail/Username.
        var user = await FindUserByEmailAsync(model.Email);
        if (model.Invited)
        {
            if (user is null) return RedirectToAction(nameof(Register), new { invited = true });
            if (!user.EmailConfirmed) return ResumeInvitedVerification(model.Email);
        }
        if (user is null)
        {
            ModelState.AddModelError(string.Empty, "Invalid sign-in attempt. If needed, use password setup to regain access.");
            return View(model);
        }

        Microsoft.AspNetCore.Identity.SignInResult result;
        try
        {
            result = await signInManager.PasswordSignInAsync(user, model.Password, model.RememberMe, lockoutOnFailure: true);
        }
        catch
        {
            // Legacy hash failures must not reveal stored hash details to the caller.
            ModelState.AddModelError(string.Empty, "Invalid sign-in attempt. If needed, use password setup to regain access.");
            return View(model);
        }
        if (result.Succeeded)
        {
            return await RedirectToUserDestinationAsync(model.ReturnUrl);
        }

        ModelState.AddModelError(string.Empty, "Invalid sign-in attempt. If needed, use password setup to regain access.");
        return View(model);
    }

    [Authorize, HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await signInManager.SignOutAsync();
        return RedirectToAction("Index", "Home");
    }

    [AllowAnonymous, HttpGet]
    public IActionResult ForgotPassword() => View(new ForgotPasswordViewModel());

    [AllowAnonymous, HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordViewModel model)
    {
        model.Email = model.Email?.Trim() ?? string.Empty;
        if (!ModelState.IsValid) return View(model);

        if (!IsOtpRequestAllowed())
        {
            ViewBag.StatusMessage = "Too many verification requests. Please try again later.";
            return View(model);
        }

        var user = await FindUserByEmailAsync(model.Email);
        if (user is not null && !string.IsNullOrWhiteSpace(user.Email))
            await RequestPasswordRecoveryCodeSafeAsync(user);

        // The pending-email cookie is issued for every request so the next page and the
        // response do not disclose whether the account exists.
        SetPendingRecoveryCookie(model.Email);
        TempData["StatusMessage"] = GenericRecoveryRequestMessage;
        return RedirectToAction(nameof(VerifyRecoveryCode));
    }

    [AllowAnonymous, HttpGet]
    public IActionResult VerifyRecoveryCode()
    {
        if (!TryReadPendingRecoveryEmail(out var email))
        {
            TempData["StatusMessage"] = RecoveryStartAgainMessage;
            return RedirectToAction(nameof(ForgotPassword));
        }

        ViewData["EmailHint"] = MaskEmail(email);
        return View(new PasswordRecoveryOtpViewModel());
    }

    [AllowAnonymous, HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> VerifyRecoveryCode(PasswordRecoveryOtpViewModel model)
    {
        if (!TryReadPendingRecoveryEmail(out var email))
        {
            TempData["StatusMessage"] = RecoveryStartAgainMessage;
            return RedirectToAction(nameof(ForgotPassword));
        }

        ViewData["EmailHint"] = MaskEmail(email);
        if (!ModelState.IsValid) return View(model);

        var user = await FindUserByEmailAsync(email);
        if (user is null)
        {
            ModelState.AddModelError(string.Empty, InvalidCodeMessage);
            return View(model);
        }

        var outcome = await VerifyPasswordRecoveryCodeSafeAsync(user, model.Code);
        if (outcome != OtpVerificationOutcome.Success)
        {
            // Expired, exhausted, invalid and internal failures share one message.
            ModelState.AddModelError(string.Empty, InvalidCodeMessage);
            return View(model);
        }

        var authorization = await CreatePasswordRecoveryAuthorizationSafeAsync(user);
        if (authorization is null)
        {
            ModelState.AddModelError(string.Empty, "We could not complete verification. Request a new code and try again.");
            return View(model);
        }

        ClearPendingRecoveryCookie();
        SetRecoveryAuthorizationCookie(user.Id, authorization);
        return RedirectToAction(nameof(ResetPassword));
    }

    [AllowAnonymous, HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ResendRecoveryCode()
    {
        if (!TryReadPendingRecoveryEmail(out var email))
        {
            TempData["StatusMessage"] = RecoveryStartAgainMessage;
            return RedirectToAction(nameof(ForgotPassword));
        }

        if (!IsOtpRequestAllowed())
        {
            TempData["StatusMessage"] = "Too many verification requests. Please try again later.";
            return RedirectToAction(nameof(VerifyRecoveryCode));
        }

        var user = await FindUserByEmailAsync(email);
        if (user is not null && !string.IsNullOrWhiteSpace(user.Email))
            await RequestPasswordRecoveryCodeSafeAsync(user);

        TempData["StatusMessage"] = GenericRecoveryResendMessage;
        return RedirectToAction(nameof(VerifyRecoveryCode));
    }

    [AllowAnonymous, HttpGet]
    public async Task<IActionResult> ResetPassword()
    {
        if (!TryReadRecoveryAuthorization(out var authorization))
        {
            TempData["StatusMessage"] = RecoveryStartAgainMessage;
            return RedirectToAction(nameof(ForgotPassword));
        }

        var user = await FindUserByIdAsync(authorization.UserId);
        if (user is null || !await IsPasswordRecoveryAuthorizationValidSafeAsync(user, authorization.Nonce))
        {
            ClearRecoveryAuthorizationCookie();
            TempData["StatusMessage"] = RecoveryStartAgainMessage;
            return RedirectToAction(nameof(ForgotPassword));
        }

        return View(new ResetPasswordViewModel());
    }

    [AllowAnonymous, HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetPassword(ResetPasswordViewModel model)
    {
        // Authorization is checked before model validation so the reset form can never be
        // rendered or processed without a successful recovery OTP verification.
        if (!TryReadRecoveryAuthorization(out var authorization))
        {
            TempData["StatusMessage"] = RecoveryStartAgainMessage;
            return RedirectToAction(nameof(ForgotPassword));
        }

        if (!ModelState.IsValid) return View(model);

        var user = await FindUserByIdAsync(authorization.UserId);
        if (user is null)
        {
            ClearRecoveryAuthorizationCookie();
            TempData["StatusMessage"] = RecoveryStartAgainMessage;
            return RedirectToAction(nameof(ForgotPassword));
        }

        var result = await ResetPasswordWithRecoveryAuthorizationSafeAsync(user, authorization.Nonce, model.NewPassword);
        switch (result.Outcome)
        {
            case PasswordResetOutcome.Success:
                ClearRecoveryAuthorizationCookie();
                TempData["StatusMessage"] = "Your password has been reset. Sign in with your new password.";
                return RedirectToAction(nameof(Login));
            case PasswordResetOutcome.PasswordRejected:
                foreach (var error in result.Errors) ModelState.AddModelError(string.Empty, error);
                return View(model);
            case PasswordResetOutcome.InvalidAuthorization:
                ClearRecoveryAuthorizationCookie();
                TempData["StatusMessage"] = RecoveryStartAgainMessage;
                return RedirectToAction(nameof(ForgotPassword));
            default:
                ModelState.AddModelError(string.Empty, "The password could not be reset. Please try again.");
                return View(model);
        }
    }

    [Authorize, HttpGet]
    public IActionResult Invite() => RedirectToAction(nameof(WorkSpaceController.Index), "WorkSpace");

    [AllowAnonymous, HttpGet]
    public IActionResult AccessDenied() => View();

    private Task<User?> FindUserByEmailAsync(string email)
    {
        var normalizedEmail = userManager.NormalizeEmail(email.Trim());
        return db.Users.FirstOrDefaultAsync(user =>
            user.NormalizedEmail == normalizedEmail ||
            (user.Email != null && user.Email.ToUpper() == normalizedEmail));
    }

    private Task<User?> FindUserByIdAsync(int userId) => userManager.FindByIdAsync(userId.ToString());

    private async Task RequestPasswordRecoveryCodeSafeAsync(User user)
    {
        try
        {
            await emailOtpService.RequestPasswordRecoveryCodeAsync(user);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(
                "Password recovery code request failed for user {UserId}. Failure type: {FailureType}.",
                user.Id,
                exception.GetType().Name);
        }
    }

    private async Task<OtpVerificationOutcome> VerifyPasswordRecoveryCodeSafeAsync(User user, string code)
    {
        try
        {
            return await emailOtpService.VerifyPasswordRecoveryCodeAsync(user, code);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(
                "Password recovery verification failed for user {UserId}. Failure type: {FailureType}.",
                user.Id,
                exception.GetType().Name);
            return OtpVerificationOutcome.Failed;
        }
    }

    private async Task<PasswordRecoveryAuthorization?> CreatePasswordRecoveryAuthorizationSafeAsync(User user)
    {
        try
        {
            return await passwordRecoveryService.CreateAuthorizationAsync(user);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(
                "Password recovery authorization failed for user {UserId}. Failure type: {FailureType}.",
                user.Id,
                exception.GetType().Name);
            return null;
        }
    }

    private async Task<bool> IsPasswordRecoveryAuthorizationValidSafeAsync(User user, string nonce)
    {
        try
        {
            return await passwordRecoveryService.IsAuthorizationValidAsync(user, nonce);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(
                "Password recovery authorization check failed for user {UserId}. Failure type: {FailureType}.",
                user.Id,
                exception.GetType().Name);
            return false;
        }
    }

    private async Task<PasswordResetResult> ResetPasswordWithRecoveryAuthorizationSafeAsync(
        User user,
        string nonce,
        string newPassword)
    {
        try
        {
            return await passwordRecoveryService.ResetPasswordAsync(user, nonce, newPassword);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(
                "Password reset failed for user {UserId}. Failure type: {FailureType}.",
                user.Id,
                exception.GetType().Name);
            return PasswordResetResult.Failed();
        }
    }

    private CookieOptions CreateRecoveryCookieOptions(TimeSpan lifetime) => new()
    {
        HttpOnly = true,
        Secure = !environment.IsDevelopment() || Request.IsHttps,
        SameSite = SameSiteMode.Lax,
        Path = RecoveryCookiePath,
        IsEssential = true,
        MaxAge = lifetime
    };

    private void SetPendingRecoveryCookie(string email)
    {
        var payload = new PendingRecoveryEmail(email.Trim(), DateTimeOffset.UtcNow.Add(PendingRecoveryLifetime));
        Response.Cookies.Append(
            PendingRecoveryCookieName,
            Protect(_pendingRecoveryProtector, payload),
            CreateRecoveryCookieOptions(PendingRecoveryLifetime));
    }

    private bool TryReadPendingRecoveryEmail(out string email)
    {
        email = string.Empty;
        if (!TryUnprotect(_pendingRecoveryProtector, Request.Cookies[PendingRecoveryCookieName], out PendingRecoveryEmail? payload) ||
            payload is null || payload.ExpiresUtc < DateTimeOffset.UtcNow || string.IsNullOrWhiteSpace(payload.Email))
            return false;

        email = payload.Email;
        return true;
    }

    private void ClearPendingRecoveryCookie() => DeleteRecoveryCookie(PendingRecoveryCookieName);

    private void SetRecoveryAuthorizationCookie(int userId, PasswordRecoveryAuthorization authorization)
    {
        var payload = new RecoveryAuthorizationCookie(userId, authorization.Nonce, authorization.ExpiresUtc);
        var lifetime = authorization.ExpiresUtc - DateTimeOffset.UtcNow;
        Response.Cookies.Append(
            RecoveryAuthorizationCookieName,
            Protect(_recoveryAuthorizationProtector, payload),
            CreateRecoveryCookieOptions(lifetime > TimeSpan.Zero ? lifetime : TimeSpan.FromMinutes(1)));
    }

    private bool TryReadRecoveryAuthorization(out RecoveryAuthorizationCookie authorization)
    {
        if (TryUnprotect(_recoveryAuthorizationProtector, Request.Cookies[RecoveryAuthorizationCookieName], out RecoveryAuthorizationCookie? payload) &&
            payload is not null && payload.UserId > 0 &&
            payload.ExpiresUtc >= DateTimeOffset.UtcNow && !string.IsNullOrWhiteSpace(payload.Nonce))
        {
            authorization = payload;
            return true;
        }

        authorization = default!;
        return false;
    }

    private void ClearRecoveryAuthorizationCookie() => DeleteRecoveryCookie(RecoveryAuthorizationCookieName);

    private void DeleteRecoveryCookie(string name)
    {
        var options = CreateRecoveryCookieOptions(TimeSpan.Zero);
        options.MaxAge = null;
        Response.Cookies.Delete(name, options);
    }

    private async Task RequestRegistrationCodeSafeAsync(User user)
    {
        try
        {
            await emailOtpService.RequestRegistrationCodeAsync(user);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Keep the user-facing response generic; the service has already avoided logging
            // the OTP or the email body.
            logger.LogError(
                "Registration verification code request failed for user {UserId}. Failure type: {FailureType}.",
                user.Id,
                exception.GetType().Name);
        }
    }

    private async Task<OtpVerificationOutcome> VerifyRegistrationCodeSafeAsync(User user, string code)
    {
        try
        {
            return await emailOtpService.VerifyRegistrationCodeAsync(user, code);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(
                "Registration verification failed for user {UserId}. Failure type: {FailureType}.",
                user.Id,
                exception.GetType().Name);
            return OtpVerificationOutcome.Failed;
        }
    }

    private IActionResult DuplicateEmail(RegisterViewModel model)
    {
        if (model.Invited)
            return RedirectToAction(nameof(InvitationAccess));
        ModelState.AddModelError(nameof(model.Email), DuplicateEmailMessage);
        return View(model);
    }

    private bool IsOtpRequestAllowed() =>
        otpRateLimiter.TryAcquire(HttpContext.Connection.RemoteIpAddress?.ToString(), DateTimeOffset.UtcNow);

    private void BindInvitedEmail(string? submitted, string stored)
    {
        if (userManager.NormalizeEmail(submitted?.Trim()) == userManager.NormalizeEmail(stored)) return;
        ModelState.Remove("Email");
        ModelState.AddModelError("Email", "Use the email address that received this invitation.");
    }

    private string CreateVerifyTicket(string email, bool invited = false) =>
        Protect(_verifyTicketProtector, new VerifyEmailTicket(email.Trim(), DateTimeOffset.UtcNow.Add(VerifyTicketLifetime), invited));

    private IActionResult ResumeInvitedVerification(string email)
    {
        TempData["StatusMessage"] = "Finish registration by entering your verification code or requesting a new one. Then sign in with your password to review the invitation.";
        return RedirectToAction(nameof(VerifyEmail), new { ticket = CreateVerifyTicket(email, invited: true) });
    }

    private bool TryReadVerifyTicket(string? ticket, out VerifyEmailTicket ticketData)
    {
        if (TryUnprotect(_verifyTicketProtector, ticket, out VerifyEmailTicket? parsed) &&
            parsed is not null && parsed.ExpiresUtc >= DateTimeOffset.UtcNow)
        {
            ticketData = parsed;
            return true;
        }

        ticketData = default!;
        return false;
    }

    private static string MaskEmail(string email)
    {
        var at = email.IndexOf('@');
        if (at <= 0) return "your email address";

        var local = email[..at];
        return $"{local[..1]}***{email[at..]}";
    }

    private async Task<IActionResult> RedirectAuthenticatedUserAsync(string? returnUrl = null)
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null)
        {
            await signInManager.SignOutAsync();
            return RedirectToAction(nameof(Login));
        }

        return await RedirectToUserDestinationAsync(returnUrl);
    }

    private async Task<IActionResult> RedirectToUserDestinationAsync(string? returnUrl)
    {
        if (InvitationToken is not null) return ReviewInvitation();

        if (IsSafeReturnUrl(returnUrl))
        {
            var destination = new Uri(new Uri("http://localhost"), Url.Content(returnUrl!));
            var dashboardPath = new PathString(Url.Action(nameof(DashboardController.Index), "Dashboard"));
            if (!PathString.FromUriComponent(destination).StartsWithSegments(dashboardPath) ||
                await workspaceAccess.GetSelectedWorkspaceIdAsync() is not null)
                return LocalRedirect(returnUrl!);
        }

        return await workspaceAccess.GetSelectedWorkspaceIdAsync() is not null
            ? RedirectToAction(nameof(DashboardController.Index), "Dashboard")
            : RedirectToAction(nameof(WorkSpaceController.Index), "WorkSpace");
    }

    private bool IsSafeReturnUrl(string? returnUrl)
    {
        if (!Url.IsLocalUrl(returnUrl)) return false;

        var path = new Uri(new Uri("http://localhost"), returnUrl!).AbsolutePath;
        return !string.Equals(path, Url.Action(nameof(Login)), StringComparison.OrdinalIgnoreCase) &&
               !string.Equals(path, Url.Action(nameof(Register)), StringComparison.OrdinalIgnoreCase) &&
               !string.Equals(path, Url.Action(nameof(Logout)), StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqlException sqlException &&
                sqlException.Errors.Cast<SqlError>().Any(error => error.Number is 2601 or 2627))
                return true;
        }

        return false;
    }

    private static string Protect<T>(IDataProtector protector, T value) =>
        WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(protector.Protect(JsonSerializer.Serialize(value))));

    private static bool TryUnprotect<T>(IDataProtector protector, string? value, out T? result)
    {
        result = default;
        try
        {
            if (string.IsNullOrWhiteSpace(value)) return false;
            var protectedValue = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(value));
            result = JsonSerializer.Deserialize<T>(protector.Unprotect(protectedValue));
            return result is not null;
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException or JsonException)
        {
            return false;
        }
    }

    private sealed record VerifyEmailTicket(string Email, DateTimeOffset ExpiresUtc, bool Invited = false);
    private sealed record PendingRecoveryEmail(string Email, DateTimeOffset ExpiresUtc);
    private sealed record RecoveryAuthorizationCookie(int UserId, string Nonce, DateTimeOffset ExpiresUtc);
}
