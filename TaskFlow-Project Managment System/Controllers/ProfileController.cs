using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Models.ViewModels;
using TaskFlow_Project_Managment_System.Services;
using TaskState = TaskFlow_Project_Managment_System.Models.Enums.TaskStatus.Taskstatus;

namespace TaskFlow_Project_Managment_System.Controllers;

[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class ProfileController(
    WorkFlowContext db,
    UserManager<User> userManager,
    SignInManager<User> signInManager,
    WorkspaceAccessService workspaceAccess,
    AccountDeletionService accountDeletion,
    ILogger<ProfileController> logger) : Controller
{
    // Typed by the user to confirm "Delete my account".
    public const string DeleteConfirmationWord = "DELETE";

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        if (await workspaceAccess.GetCurrentUserAsync() is not { } user) return Challenge();

        // Personal statistics cover active (non-archived) work in every workspace.
        var assignedStatuses = await db.TaskAssignees.AsNoTracking()
            .Where(link => link.UserId == user.Id && !link.Task.IsArchived && !link.Task.projects.IsArchived)
            .Select(link => link.Task.BoardColumn.Status)
            .ToListAsync();
        var trackedSpans = await db.TimeEntries.AsNoTracking()
            .Where(entry => entry.UserId == user.Id && entry.EndTime != null)
            .Select(entry => new { entry.StartTime, EndTime = entry.EndTime!.Value })
            .ToListAsync();

        var model = new ProfileViewModel(
            user.FullName,
            user.Email ?? string.Empty,
            user.EmailConfirmed,
            user.UserName ?? string.Empty,
            user.PhoneNumber,
            (await userManager.GetRolesAsync(user)).Order().ToList(),
            await workspaceAccess.GetMembershipWorkspaceNameAsync(),
            await db.WorkSpaces.AsNoTracking().Where(workspace => workspace.OwnerId == user.Id)
                .OrderBy(workspace => workspace.Name).Select(workspace => workspace.Name).ToListAsync(),
            assignedStatuses.Count(status => status != TaskState.Done),
            assignedStatuses.Count(status => status == TaskState.Done),
            Math.Round(trackedSpans.Sum(span => (decimal)(span.EndTime - span.StartTime).TotalHours), 2),
            await db.Comments.CountAsync(comment => comment.UserId == user.Id),
            await accountDeletion.CanDeleteAsync(user));
        return View(model);
    }

    // Only members whose sole role is User; AccountDeletionService also refuses Admins and workspace owners.
    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = SystemRoles.User)]
    public async Task<IActionResult> DeleteAccount(string? confirmation, CancellationToken cancellationToken)
    {
        if (await workspaceAccess.GetCurrentUserAsync() is not { } user) return Challenge();
        if (!await accountDeletion.CanDeleteAsync(user)) return Forbid();

        if (!string.Equals(confirmation?.Trim(), DeleteConfirmationWord, StringComparison.Ordinal))
        {
            TempData["ProfileError"] = $"Type {DeleteConfirmationWord} to confirm that you want to delete your account.";
            return RedirectToAction(nameof(Index), null, null, "delete-account");
        }

        var userId = user.Id;
        if (!await accountDeletion.AnonymizeAsync(user, cancellationToken))
        {
            TempData["ProfileError"] = "Your account could not be deleted. Please try again.";
            return RedirectToAction(nameof(Index), null, null, "delete-account");
        }

        logger.LogInformation("User {UserId} deleted their account.", userId);
        await signInManager.SignOutAsync();
        return RedirectToAction(nameof(AccountDeleted));
    }

    [AllowAnonymous, HttpGet]
    public IActionResult AccountDeleted() => View();
}
