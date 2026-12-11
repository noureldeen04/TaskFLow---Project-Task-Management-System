using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Models.Enums;

namespace TaskFlow_Project_Managment_System.Services;

/// <summary>
/// "Delete my account" for members whose only role is User. The account is anonymized rather than removed:
/// comments, replies, attachments, created tasks and time entries reference the user with Restrict foreign keys,
/// and they stay so teammates' discussions and reports remain intact, shown as "Deleted user". Everything that
/// identifies or signs in the person is removed, and the account can never sign in again.
/// </summary>
public sealed class AccountDeletionService(
    WorkFlowContext db,
    UserManager<User> userManager,
    ActivityLogService activityLog,
    ILogger<AccountDeletionService> logger)
{
    public const string DeletedUserName = "Deleted user";

    /// <summary>Only plain Users may delete themselves: not Admins, and not anyone who owns a workspace.</summary>
    public async Task<bool> CanDeleteAsync(User user)
    {
        var roles = await userManager.GetRolesAsync(user);
        return roles.Contains(SystemRoles.User) && !roles.Contains(SystemRoles.Admin) && !roles.Contains(SystemRoles.Owner) &&
               !await db.WorkSpaces.AnyAsync(workspace => workspace.OwnerId == user.Id);
    }

    public async Task<bool> AnonymizeAsync(User user, CancellationToken cancellationToken = default)
    {
        if (!await CanDeleteAsync(user)) return false;

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Leave the workspace the same way "Leave workspace" does, and record it for the workspace owner.
        if (user.WorkspaceId is int workspaceId)
            await activityLog.QueueAsync(workspaceId, ActivityEntityType.Workspace, workspaceId, ActivityActionType.Removed,
                $"{user.FullName} deleted their account and left the workspace.");
        db.TeamMembers.RemoveRange(db.TeamMembers.Where(link => link.UserId == user.Id));
        db.TaskAssignees.RemoveRange(db.TaskAssignees.Where(link => link.UserId == user.Id));
        db.Notifications.RemoveRange(db.Notifications.Where(notification => notification.UserId == user.Id));

        // Stop a running timer; recorded time is kept. EndTime must be after StartTime (check constraint).
        var now = DateTime.UtcNow;
        foreach (var entry in await db.TimeEntries.Where(entry => entry.UserId == user.Id && entry.EndTime == null)
                     .ToListAsync(cancellationToken))
            entry.EndTime = entry.StartTime < now ? now : entry.StartTime.AddSeconds(1);

        // Sign-in data: external logins, claims and tokens (OTP and recovery state).
        db.UserLogins.RemoveRange(db.UserLogins.Where(login => login.UserId == user.Id));
        db.UserClaims.RemoveRange(db.UserClaims.Where(claim => claim.UserId == user.Id));
        db.UserTokens.RemoveRange(db.UserTokens.Where(token => token.UserId == user.Id));
        db.UserRoles.RemoveRange(db.UserRoles.Where(role => role.UserId == user.Id));

        // Personal data. The placeholder address is unique per user and can never receive mail (.invalid).
        var placeholder = $"deleted-{user.Id}@deleted.invalid";
        user.FullName = DeletedUserName;
        user.Email = placeholder;
        user.NormalizedEmail = userManager.NormalizeEmail(placeholder);
        user.UserName = placeholder;
        user.NormalizedUserName = userManager.NormalizeName(placeholder);
        user.EmailConfirmed = false;
        user.PhoneNumber = null;
        user.PhoneNumberConfirmed = false;
        user.PasswordHash = null;
        user.TwoFactorEnabled = false;
        user.WorkspaceId = null;
        user.LockoutEnabled = true;
        user.LockoutEnd = DateTimeOffset.MaxValue;
        user.AccessFailedCount = 0;
        await db.SaveChangesAsync(cancellationToken);

        // A new security stamp, together with the removed roles, signs out every other browser on its next request.
        var stamp = await userManager.UpdateSecurityStampAsync(user);
        if (!stamp.Succeeded)
        {
            logger.LogError("Account deletion for user {UserId} failed: {Codes}.", user.Id,
                string.Join(", ", stamp.Errors.Select(error => error.Code)));
            return false; // Disposing the transaction without committing rolls everything back.
        }

        await transaction.CommitAsync(cancellationToken);
        return true;
    }
}
