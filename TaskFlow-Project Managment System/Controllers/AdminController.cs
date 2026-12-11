using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TaskFlow_Project_Managment_System.Models.Enums;
using TaskFlow_Project_Managment_System.Models.ViewModels;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow_Project_Managment_System.Controllers;

/// <summary>Platform Admin Panel: users and teams, usage, settings, plans and billing, data export. Admin role only.</summary>
[Authorize(Roles = SystemRoles.Admin)]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AdminController(
    AdminPanelService panel,
    SystemSettingsService systemSettings,
    SubscriptionService subscriptions,
    AdminDataExportService export,
    WorkspaceAccessService workspaceAccess,
    ILogger<AdminController> logger) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(await panel.GetOverviewAsync(cancellationToken));

    // ---- Users and teams ----

    [HttpGet]
    public async Task<IActionResult> Users(string? q, int page = 1, CancellationToken cancellationToken = default)
    {
        if (await workspaceAccess.GetCurrentUserIdAsync() is not int currentUserId) return Challenge();
        return View(await panel.GetUsersAsync(q, page, currentUserId, cancellationToken));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> UserAction(int id, AdminUserAction userAction, string? q, int page = 1)
    {
        if (!ModelState.IsValid || id <= 0 || !Enum.IsDefined(userAction)) return BadRequest();
        if (await workspaceAccess.GetCurrentUserIdAsync() is not int currentUserId) return Challenge();

        var result = await panel.ApplyAsync(id, userAction, currentUserId);
        if (result == AdminUserActionResult.NotFound) return NotFound();
        if (result == AdminUserActionResult.Done)
        {
            logger.LogInformation("Admin {AdminId} applied {Action} to user {UserId}.", currentUserId, userAction, id);
            TempData["AdminSuccess"] = userAction switch
            {
                AdminUserAction.MakeAdmin => "The user is now an Admin.",
                AdminUserAction.RemoveAdmin => "Admin access was removed.",
                AdminUserAction.Lock => "The account is locked and signed out.",
                _ => "The account is unlocked."
            };
        }
        else
        {
            TempData["AdminError"] = result == AdminUserActionResult.NotAllowed
                ? "That change is not allowed for this account."
                : "The change could not be saved. Please try again.";
        }

        return RedirectToAction(nameof(Users), new { q, page });
    }

    [HttpGet]
    public async Task<IActionResult> Teams(int? workspaceId, CancellationToken cancellationToken) =>
        View(await panel.GetTeamsAsync(workspaceId is > 0 ? workspaceId : null, cancellationToken));

    // ---- Subscriptions and billing ----

    [HttpGet]
    public async Task<IActionResult> Subscriptions(CancellationToken cancellationToken) =>
        View(await panel.GetSubscriptionsAsync(cancellationToken));

    [HttpGet]
    public async Task<IActionResult> Billing(int id, CancellationToken cancellationToken)
    {
        var model = id > 0 ? await panel.GetBillingAsync(id, cancellationToken) : null;
        return model is null ? NotFound() : View(model);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateSubscription(int id, SubscriptionPlan plan, SubscriptionStatus status, DateTime? renewsAt,
        string? notes, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid || id <= 0 || !Enum.IsDefined(plan) || !Enum.IsDefined(status) || notes?.Length > 1000)
            return BadRequest();
        if (!await subscriptions.UpdateAsync(id, plan, status, renewsAt, notes, cancellationToken)) return NotFound();

        TempData["AdminSuccess"] = $"The workspace is now on {SubscriptionService.Info(plan).Name} ({SubscriptionService.StatusName(status)}).";
        return RedirectToAction(nameof(Billing), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> AddPayment(int id, decimal amount, string? description, DateTime? paidAt,
        CancellationToken cancellationToken)
    {
        if (id <= 0) return BadRequest();
        if (!ModelState.IsValid || amount is < 0 or > 1_000_000 || string.IsNullOrWhiteSpace(description) || description.Trim().Length > 200 ||
            paidAt is null || paidAt.Value.Date > DateTime.UtcNow.Date)
        {
            TempData["AdminError"] = "Enter an amount from 0 to 1,000,000, a description of up to 200 characters, and a payment date that is not in the future.";
            return RedirectToAction(nameof(Billing), new { id });
        }

        if (await workspaceAccess.GetCurrentUserIdAsync() is not int currentUserId) return Challenge();
        if (!await subscriptions.AddPaymentAsync(id, amount, description, paidAt.Value, currentUserId, cancellationToken)) return NotFound();

        TempData["AdminSuccess"] = $"Payment of {amount.ToString("C", CultureInfo.GetCultureInfo("en-US"))} recorded.";
        return RedirectToAction(nameof(Billing), new { id });
    }

    // ---- System settings ----

    [HttpGet]
    public async Task<IActionResult> Settings(CancellationToken cancellationToken) =>
        View(AdminSettingsViewModel.From(await systemSettings.GetAsync(cancellationToken)));

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Settings(AdminSettingsViewModel model, CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(model.DefaultPlan)) ModelState.AddModelError(nameof(model.DefaultPlan), "Choose a plan.");
        if (!ModelState.IsValid) return View(model);
        if (await workspaceAccess.GetCurrentUserIdAsync() is not int currentUserId) return Challenge();

        await systemSettings.SaveAsync(model.AllowPublicRegistration, model.MaxAttachmentSizeMb, model.MaintenanceMessage,
            model.DefaultPlan, currentUserId, cancellationToken);
        logger.LogInformation("Admin {AdminId} updated system settings.", currentUserId);
        TempData["AdminSuccess"] = "Settings saved.";
        return RedirectToAction(nameof(Settings));
    }

    // ---- Data export ----

    [HttpGet]
    public async Task<IActionResult> Export(CancellationToken cancellationToken) =>
        View(new AdminExportViewModel(await panel.GetWorkspaceOptionsAsync(cancellationToken)));

    // POST so a link or prefetch can never start a download of the whole platform's data.
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Download(int? workspaceId, CancellationToken cancellationToken)
    {
        if (workspaceId is <= 0) workspaceId = null;
        if (workspaceId is int id && (await panel.GetWorkspaceOptionsAsync(cancellationToken)).All(option => option.Id != id))
            return NotFound();

        var zip = await export.CreateZipAsync(workspaceId, cancellationToken);
        logger.LogInformation("Admin {AdminId} downloaded a data export ({Scope}).",
            await workspaceAccess.GetCurrentUserIdAsync(), workspaceId is null ? "all data" : $"workspace {workspaceId}");
        var name = workspaceId is null ? "taskflow-export" : $"taskflow-workspace-{workspaceId}-export";
        return File(zip, "application/zip", $"{name}-{DateTime.UtcNow:yyyyMMdd-HHmm}.zip");
    }
}
