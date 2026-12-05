using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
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
    ILogger<AccountController> logger) : Controller
{
    private readonly IDataProtector _setupProtector = protectionProvider.CreateProtector("TaskFlow.AccountSetup.v1");
    private readonly IDataProtector _invitationProtector = protectionProvider.CreateProtector("TaskFlow.WorkspaceInvitation.v1");
    private static readonly TimeSpan SetupLifetime = TimeSpan.FromDays(3);
    private static readonly TimeSpan InvitationLifetime = TimeSpan.FromDays(7);

    [HttpGet]
    public IActionResult Register(string? invitationToken = null)
    {
        if (User.Identity?.IsAuthenticated == true) return RedirectToAction("Index", "Home");
        // Keep accepting legacy invitation URLs while workspace joining moves to its own flow.
        _ = invitationToken;
        return View(new RegisterViewModel());
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(RegisterViewModel model)
    {
        model.Email = model.Email.Trim();
        model.FullName = model.FullName.Trim();

        if (!ModelState.IsValid) return View(model);

        // Check the stored email as well as Identity's normalized-email validator. Older users may
        // not have NormalizedEmail populated yet.
        if (await FindUserByEmailAsync(model.Email) is not null)
        {
            ViewBag.StatusMessage = "If registration can proceed, a confirmation message will be sent to that address.";
            return View("RegistrationPending");
        }

        var user = new User
        {
            UserName = model.Email,
            Email = model.Email,
            FullName = model.FullName,
            EmailConfirmed = false,
            WorkspaceRole = WorkspaceRole.Member
        };
        var createResult = await userManager.CreateAsync(user, model.Password);
        if (!createResult.Succeeded)
        {
            foreach (var error in createResult.Errors) ModelState.AddModelError(string.Empty, error.Description);
            return View(model);
        }

        // New accounts remain outside every workspace until the separate workspace workflow runs.
        var setup = new AccountSetup(user.Email!, null, null, DateTimeOffset.UtcNow.Add(SetupLifetime));
        var setupToken = Protect(_setupProtector, setup);
        try
        {
            await SendConfirmationAsync(user, setupToken);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Unable to send account confirmation email for user {UserId}.", user.Id);
        }

        ViewBag.StatusMessage = "If registration can proceed, a confirmation message will be sent to that address.";
        return View("RegistrationPending");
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

        return View("EmailConfirmed");
    }

    [HttpGet]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true) return RedirectToAction("Index", "Home");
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
            if (Url.IsLocalUrl(model.ReturnUrl)) return Redirect(model.ReturnUrl!);
            return RedirectToAction("Index", "Home");
        }

        ModelState.AddModelError(string.Empty, "Invalid sign-in attempt. If needed, use password setup to regain access.");
        return View(model);
    }

    [Authorize, HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await signInManager.SignOutAsync();
        return RedirectToAction(nameof(Login));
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
                logger.LogError(exception, "Unable to send password setup email for user {UserId}.", user.Id);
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
        var inviteUrl = Url.ActionLink(nameof(Register), values: new { invitationToken = token });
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
            logger.LogError(exception, "Unable to send workspace invitation from user {UserId}.", inviter.Id);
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
        var link = Url.ActionLink(nameof(ConfirmEmail), values: new { userId = user.Id.ToString(), code, setup = setupToken });
        if (link is null) throw new InvalidOperationException("Could not generate the confirmation link.");
        await emailSender.SendAsync(user.Email!, "Confirm your TaskFlow account",
            $"<p>Confirm your TaskFlow account by <a href=\"{HtmlEncoder.Default.Encode(link)}\">following this link</a>.</p>");
    }

    private async Task SendPasswordSetupAsync(User user, string token)
    {
        var code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
        var link = Url.ActionLink(nameof(ResetPassword), values: new { userId = user.Id.ToString(), code });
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
