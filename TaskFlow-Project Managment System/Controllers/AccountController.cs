using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using TaskFlow_Project_Managment_System.Context;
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
    IAccountEmailSender emailSender,
    ILogger<AccountController> logger,
    IMemoryCache resendCache,
    IConfiguration configuration) : Controller
{
    private readonly IDataProtector _setupProtector = protectionProvider.CreateProtector("TaskFlow.AccountSetup.v1");
    private readonly IDataProtector _invitationProtector = protectionProvider.CreateProtector("TaskFlow.WorkspaceInvitation.v1");
    private static readonly TimeSpan SetupLifetime = TimeSpan.FromDays(3);
    private static readonly TimeSpan InvitationLifetime = TimeSpan.FromDays(7);
    private static readonly TimeSpan ConfirmationResendCooldown = TimeSpan.FromMinutes(2);

    [HttpGet]
    public async Task<IActionResult> Register(string? invitationToken = null)
    {
        if (User.Identity?.IsAuthenticated == true)
            return await RedirectAuthenticatedUserAsync();
        // Keep accepting legacy invitation URLs while workspace joining moves to its own flow.
        _ = invitationToken;
        return View(new RegisterViewModel());
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(RegisterViewModel model)
    {
        model.Email = model.Email?.Trim() ?? string.Empty;
        model.FullName = model.FullName?.Trim() ?? string.Empty;

        if (!ModelState.IsValid) return View(model);

        // Check the stored email as well as Identity's normalized-email validator. Older users may
        // not have NormalizedEmail populated yet.
        if (await FindUserByEmailAsync(model.Email) is not null)
            return RegistrationPending(model.Email);

        var user = new User
        {
            UserName = model.Email,
            Email = model.Email,
            FullName = model.FullName,
            EmailConfirmed = false,
            WorkspaceRole = WorkspaceRole.Member
        };
        IdentityResult createResult;
        try
        {
            createResult = await userManager.CreateAsync(user, model.Password);
        }
        catch (DbUpdateException exception) when (IsUniqueConstraintViolation(exception))
        {
            // A parallel registration may have inserted the same normalized username after
            // the email lookup. Return the same neutral response used for existing accounts.
            return RegistrationPending(model.Email);
        }

        if (!createResult.Succeeded)
        {
            if (createResult.Errors.Any(error => error.Code is "DuplicateEmail" or "DuplicateUserName"))
                return RegistrationPending(model.Email);

            foreach (var error in createResult.Errors) ModelState.AddModelError(string.Empty, error.Description);
            return View(model);
        }

        // New accounts remain outside every workspace until the separate workspace workflow runs.
        var setup = new AccountSetup(user.Email!, null, null, DateTimeOffset.UtcNow.Add(SetupLifetime));
        var setupToken = Protect(_setupProtector, setup);
        if (TryAcquireConfirmationSend(user.Email!))
        {
            try
            {
                await SendConfirmationAsync(user, setupToken);
            }
            catch (Exception exception)
            {
                logger.LogError(
                    "Confirmation email was not accepted for user {UserId}. Failure type: {FailureType}.",
                    user.Id,
                    exception.GetType().Name);
            }
        }

        return RegistrationPending(model.Email);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ResendConfirmation(ResendConfirmationViewModel model)
    {
        model.Email = model.Email?.Trim() ?? string.Empty;
        if (!ModelState.IsValid) return View("RegistrationPending", model);

        if (TryAcquireConfirmationSend(model.Email))
        {
            try
            {
                var user = await FindUserByEmailAsync(model.Email);
                if (user is not null && !user.EmailConfirmed && !string.IsNullOrWhiteSpace(user.Email))
                {
                    var setup = new AccountSetup(
                        user.Email,
                        null,
                        null,
                        DateTimeOffset.UtcNow.Add(SetupLifetime));
                    await SendConfirmationAsync(user, Protect(_setupProtector, setup));
                }
            }
            catch (Exception exception)
            {
                logger.LogError("Confirmation resend failed. Failure type: {FailureType}.", exception.GetType().Name);
            }
        }

        ViewBag.StatusMessage = "Your request was received. If this address belongs to an unconfirmed account, TaskFlow may send a confirmation link, but we cannot confirm that it reached your inbox. If it does not arrive, you can request another after a short wait.";
        return View("RegistrationPending", model);
    }

    [HttpGet]
    public async Task<IActionResult> ConfirmEmail(string userId, string code, string setup)
    {
        var user = await userManager.FindByIdAsync(userId);
        if (user is null || !TryDecode(code, out var decodedCode) || !TryUnprotect(_setupProtector, setup, out AccountSetup? setupData) ||
            setupData is null || setupData.ExpiresUtc < DateTimeOffset.UtcNow ||
            !string.Equals(setupData.Email, user.Email, StringComparison.OrdinalIgnoreCase))
            return View("AccountLinkInvalid");

        var result = await userManager.ConfirmEmailAsync(user, decodedCode);
        if (!result.Succeeded) return View("AccountLinkInvalid");

        try
        {
            // Older confirmation links may still contain workspace setup data. New registration
            // links contain neither value and only confirm the email.
            if (!string.IsNullOrWhiteSpace(setupData.NewWorkspaceName) ||
                !string.IsNullOrWhiteSpace(setupData.InvitationToken))
                await CompleteWorkspaceSetupAsync(user, setupData);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Unable to complete workspace setup for user {UserId}.", user.Id);
            return View("WorkspaceSetupFailed");
        }

        TempData["StatusMessage"] = "Your email has been confirmed. You can sign in now.";
        return RedirectToAction(nameof(Login));
    }

    [HttpGet]
    public async Task<IActionResult> Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
            return await RedirectAuthenticatedUserAsync(returnUrl);
        return View(new LoginViewModel { ReturnUrl = returnUrl });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model)
    {
        if (!ModelState.IsValid) return View(model);

        // Query by the stored email because pre-Identity rows may not have NormalizedEmail/Username.
        var user = await FindUserByEmailAsync(model.Email);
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
            return RedirectToUserDestination(user, model.ReturnUrl);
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

    [HttpGet]
    public IActionResult ForgotPassword() => View(new ForgotPasswordViewModel());

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordViewModel model)
    {
        if (!ModelState.IsValid) return View(model);

        var user = await FindUserByEmailAsync(model.Email);
        if (user is not null && !string.IsNullOrWhiteSpace(user.Email))
        {
            try
            {
                var token = await userManager.GeneratePasswordResetTokenAsync(user);
                await SendPasswordSetupAsync(user, token);
            }
            catch (Exception exception)
            {
                // Keep the response identical for missing users, incompatible hashes, and email failures.
            logger.LogError("Password setup email was not accepted for user {UserId}. Failure type: {FailureType}.", user.Id, exception.GetType().Name);
            }
        }

        return View("PasswordSetupPending");
    }

    [HttpGet]
    public IActionResult ResetPassword(string userId, string code)
    {
        if (!TryDecode(code, out var decoded)) return View("AccountLinkInvalid");
        return View(new ResetPasswordViewModel { UserId = userId, Token = decoded });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetPassword(ResetPasswordViewModel model)
    {
        if (!ModelState.IsValid) return View(model);

        var user = await userManager.FindByIdAsync(model.UserId);
        if (user is null) return View("AccountLinkInvalid");

        // Password reset is explicit and email-token verified. It does not attempt to identify or
        // disclose the legacy PasswordHash format, and it does not alter hashes before redemption.
        user.UserName = user.Email;
        user.EmailConfirmed = true;
        var result = await userManager.ResetPasswordAsync(user, model.Token, model.Password);
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors) ModelState.AddModelError(string.Empty, error.Description);
            return View(model);
        }

        return View("PasswordSetupComplete");
    }

    [Authorize, HttpGet]
    public IActionResult Invite() => View(new WorkspaceInvitationViewModel());

    [Authorize, HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Invite(WorkspaceInvitationViewModel model)
    {
        if (!ModelState.IsValid) return View(model);
        var inviter = await userManager.GetUserAsync(User);
        if (inviter?.WorkspaceId is not int workspaceId) return Forbid();

        var workspace = await db.WorkSpaces.SingleOrDefaultAsync(item => item.Id == workspaceId);
        if (workspace is null || (workspace.OwnerId != inviter.Id && inviter.WorkspaceRole != WorkspaceRole.Admin)) return Forbid();

        var payload = new Invitation(model.Email.Trim(), workspaceId, DateTimeOffset.UtcNow.Add(InvitationLifetime));
        var token = Protect(_invitationProtector, payload);
        var inviteUrl = CreateAccountActionLink(nameof(Register), new { invitationToken = token });
        if (inviteUrl is null) return StatusCode(StatusCodes.Status500InternalServerError);

        try
        {
            await emailSender.SendAsync(
                payload.Email,
                "TaskFlow workspace invitation",
                $"<p>You have been invited to join a TaskFlow workspace.</p><p><a href=\"{HtmlEncoder.Default.Encode(inviteUrl)}\">Accept invitation</a></p>");
        }
        catch (Exception exception)
        {
            logger.LogError("Workspace invitation email was not accepted from user {UserId}. Failure type: {FailureType}.", inviter.Id, exception.GetType().Name);
            ModelState.AddModelError(string.Empty, "The invitation could not be sent. Check the email service configuration and try again.");
            return View(model);
        }

        return View("InvitationSent");
    }

    [AllowAnonymous, HttpGet]
    public IActionResult AccessDenied() => View();

    private async Task SendConfirmationAsync(User user, string setupToken)
    {
        var token = await userManager.GenerateEmailConfirmationTokenAsync(user);
        var code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
        var link = CreateAccountActionLink(nameof(ConfirmEmail), new { userId = user.Id.ToString(), code, setup = setupToken });
        if (link is null) throw new InvalidOperationException("Could not generate the confirmation link.");
        await emailSender.SendAsync(user.Email!, "Confirm your TaskFlow account",
            $"<p>Confirm your TaskFlow account by <a href=\"{HtmlEncoder.Default.Encode(link)}\">following this link</a>.</p>");
    }

    private async Task SendPasswordSetupAsync(User user, string token)
    {
        var code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
        var link = CreateAccountActionLink(nameof(ResetPassword), new { userId = user.Id.ToString(), code });
        if (link is null) throw new InvalidOperationException("Could not generate the password setup link.");
        await emailSender.SendAsync(user.Email!, "TaskFlow password setup",
            $"<p>If you requested access recovery, <a href=\"{HtmlEncoder.Default.Encode(link)}\">choose a new password</a>.</p>");
    }

    private Task<User?> FindUserByEmailAsync(string email)
    {
        var normalizedEmail = userManager.NormalizeEmail(email.Trim());
        return db.Users.FirstOrDefaultAsync(user =>
            user.NormalizedEmail == normalizedEmail ||
            (user.Email != null && user.Email.ToUpper() == normalizedEmail));
    }

    private IActionResult RegistrationPending(string email)
    {
        return View("RegistrationPending", new ResendConfirmationViewModel { Email = email });
    }

    private async Task<IActionResult> RedirectAuthenticatedUserAsync(string? returnUrl = null)
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null)
        {
            await signInManager.SignOutAsync();
            return RedirectToAction(nameof(Login));
        }

        return RedirectToUserDestination(user, returnUrl);
    }

    private IActionResult RedirectToUserDestination(User user, string? returnUrl = null)
    {
        if (IsSafeReturnUrl(returnUrl)) return LocalRedirect(returnUrl!);

        return user.WorkspaceId is int workspaceId
            ? RedirectToAction("Details", "WorkSpace", new { id = workspaceId })
            : RedirectToAction("Create", "WorkSpace");
    }

    private bool IsSafeReturnUrl(string? returnUrl)
    {
        if (!Url.IsLocalUrl(returnUrl)) return false;

        var path = new Uri(new Uri("http://localhost"), returnUrl!).AbsolutePath;
        return !string.Equals(path, Url.Action(nameof(Login)), StringComparison.OrdinalIgnoreCase) &&
               !string.Equals(path, Url.Action(nameof(Register)), StringComparison.OrdinalIgnoreCase) &&
               !string.Equals(path, Url.Action(nameof(Logout)), StringComparison.OrdinalIgnoreCase);
    }

    private bool TryAcquireConfirmationSend(string email)
    {
        var normalizedEmail = userManager.NormalizeEmail(email.Trim()) ?? email.Trim().ToUpperInvariant();
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedEmail)));
        var cacheKey = $"confirmation-resend:{digest}";
        if (resendCache.TryGetValue(cacheKey, out _)) return false;

        resendCache.Set(cacheKey, true, ConfirmationResendCooldown);
        return true;
    }

    private string? CreateAccountActionLink(string action, object values)
    {
        var publicBaseUrl = configuration["Application:PublicBaseUrl"];
        if (string.IsNullOrWhiteSpace(publicBaseUrl))
            return Url.ActionLink(action, values: values);

        if (!Uri.TryCreate(publicBaseUrl, UriKind.Absolute, out var publicUri) ||
            (publicUri.Scheme != Uri.UriSchemeHttp && publicUri.Scheme != Uri.UriSchemeHttps) ||
            publicUri.AbsolutePath != "/")
            throw new InvalidOperationException("Application:PublicBaseUrl must be an absolute HTTP(S) origin without a path.");

        return Url.ActionLink(action, "Account", values, publicUri.Scheme, publicUri.Authority);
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

    private async Task CompleteWorkspaceSetupAsync(User user, AccountSetup setup)
    {
        if (user.WorkspaceId.HasValue) return;
        await using var transaction = await db.Database.BeginTransactionAsync();

        if (!string.IsNullOrWhiteSpace(setup.InvitationToken))
        {
            if (!TryReadInvitation(setup.InvitationToken, out var invitation) ||
                !string.Equals(invitation.Email, user.Email, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The workspace invitation is invalid or expired.");
            var workspace = await db.WorkSpaces.SingleOrDefaultAsync(item => item.Id == invitation.WorkspaceId)
                ?? throw new InvalidOperationException("The invited workspace no longer exists.");
            user.WorkspaceId = workspace.Id;
            user.WorkspaceRole = WorkspaceRole.Member;
        }
        else if (!string.IsNullOrWhiteSpace(setup.NewWorkspaceName))
        {
            var workspace = new WorkSpace { Name = setup.NewWorkspaceName.Trim(), OwnerId = user.Id };
            db.WorkSpaces.Add(workspace);
            await db.SaveChangesAsync();
            user.WorkspaceId = workspace.Id;
            user.WorkspaceRole = WorkspaceRole.Admin;
        }
        else
        {
            throw new InvalidOperationException("Workspace setup details are missing.");
        }

        var updateResult = await userManager.UpdateAsync(user);
        if (!updateResult.Succeeded) throw new InvalidOperationException("Could not save workspace membership.");
        await transaction.CommitAsync();
    }

    private bool TryReadInvitation(string? token, out Invitation invitation)
    {
        invitation = default!;
        if (!TryUnprotect(_invitationProtector, token, out Invitation? parsed) || parsed is null ||
            parsed.ExpiresUtc < DateTimeOffset.UtcNow || string.IsNullOrWhiteSpace(parsed.Email)) return false;
        invitation = parsed;
        return true;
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

    private static bool TryDecode(string value, out string decoded)
    {
        decoded = string.Empty;
        try
        {
            decoded = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(value));
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private sealed record AccountSetup(string Email, string? NewWorkspaceName, string? InvitationToken, DateTimeOffset ExpiresUtc);
    private sealed record Invitation(string Email, int WorkspaceId, DateTimeOffset ExpiresUtc);
}
