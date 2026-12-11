using System.Globalization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Models.Enums;
using TaskFlow_Project_Managment_System.Models.ViewModels;
using TaskState = TaskFlow_Project_Managment_System.Models.Enums.TaskStatus.Taskstatus;

namespace TaskFlow_Project_Managment_System.Services;

public enum AdminUserAction { MakeAdmin, RemoveAdmin, Lock, Unlock }

public enum AdminUserActionResult { Done, NotFound, NotAllowed, Failed }

/// <summary>Queries and user actions for the platform Admin Panel (Admin role only).</summary>
public sealed class AdminPanelService(WorkFlowContext db, UserManager<User> userManager, SubscriptionService subscriptions)
{
    public const int UsersPageSize = 25;
    private const string DeletedEmailSuffix = "@deleted.invalid";

    public async Task<AdminOverviewViewModel> GetOverviewAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var adminRoleId = await db.Roles.Where(role => role.Name == SystemRoles.Admin).Select(role => (int?)role.Id).SingleOrDefaultAsync(cancellationToken);
        var people = db.Users.Where(user => user.Email == null || !user.Email.EndsWith(DeletedEmailSuffix));
        var activeTasks = db.Tasks.Where(task => !task.IsArchived && !task.projects.IsArchived);

        var spans = await db.TimeEntries.Where(entry => entry.EndTime != null)
            .Select(entry => new { entry.StartTime, EndTime = entry.EndTime!.Value }).ToListAsync(cancellationToken);
        decimal Hours(IEnumerable<(DateTime Start, DateTime End)> items) =>
            Math.Round(items.Sum(item => (decimal)(item.End - item.Start).TotalHours), 1);

        var subscriptionRows = await db.WorkspaceSubscriptions.Select(item => new { item.WorkspaceId, item.Plan, item.Status }).ToListAsync(cancellationToken);
        var workspaceIds = await db.WorkSpaces.Select(item => item.Id).ToListAsync(cancellationToken);
        var byWorkspace = subscriptionRows.ToDictionary(item => item.WorkspaceId);
        var plans = workspaceIds.Select(id => byWorkspace.TryGetValue(id, out var row)
                ? SubscriptionService.EffectivePlan(new() { Plan = row.Plan, Status = row.Status }).Name
                : SubscriptionService.Info(SubscriptionPlan.Free).Name)
            .GroupBy(name => name).ToDictionary(group => group.Key, group => group.Count());

        // Last six calendar months, oldest first.
        var firstMonth = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(-5);
        var activity = await db.ActivityLogs.Where(log => log.CreatedAt >= firstMonth)
            .GroupBy(log => new { log.CreatedAt.Year, log.CreatedAt.Month })
            .Select(group => new { group.Key.Year, group.Key.Month, Count = group.Count() })
            .ToListAsync(cancellationToken);
        var months = Enumerable.Range(0, 6).Select(offset => firstMonth.AddMonths(offset)).Select(month => new AdminMonthViewModel(
            month.ToString("MMM yyyy", CultureInfo.InvariantCulture),
            activity.FirstOrDefault(item => item.Year == month.Year && item.Month == month.Month)?.Count ?? 0,
            Hours(spans.Where(span => span.StartTime >= month && span.StartTime < month.AddMonths(1)).Select(span => (span.StartTime, span.EndTime)))))
            .ToList();

        var since = now.AddDays(-30);
        var mostActive = await db.ActivityLogs.Where(log => log.CreatedAt >= since && log.WorkspaceId != null)
            .GroupBy(log => log.WorkspaceId!.Value)
            .Select(group => new { WorkspaceId = group.Key, Count = group.Count() })
            .OrderByDescending(item => item.Count).Take(5).ToListAsync(cancellationToken);
        var activeIds = mostActive.Select(row => row.WorkspaceId).ToList();
        var names = await db.WorkSpaces.Where(item => activeIds.Contains(item.Id))
            .ToDictionaryAsync(item => item.Id, item => item.Name, cancellationToken);

        return new AdminOverviewViewModel(
            await people.CountAsync(cancellationToken),
            adminRoleId is null ? 0 : await db.UserRoles.CountAsync(link => link.RoleId == adminRoleId, cancellationToken),
            await people.CountAsync(user => user.LockoutEnd != null && user.LockoutEnd > DateTimeOffset.UtcNow, cancellationToken),
            await people.CountAsync(user => !user.EmailConfirmed, cancellationToken),
            workspaceIds.Count,
            await db.Teams.CountAsync(cancellationToken),
            await db.Projects.CountAsync(project => !project.IsArchived, cancellationToken),
            await activeTasks.CountAsync(cancellationToken),
            await activeTasks.CountAsync(task => task.BoardColumn.Status == TaskState.Done, cancellationToken),
            await activeTasks.CountAsync(task => task.DueDate != null && task.DueDate < now && task.BoardColumn.Status != TaskState.Done, cancellationToken),
            Hours(spans.Select(span => (span.StartTime, span.EndTime))),
            Hours(spans.Where(span => span.StartTime >= since).Select(span => (span.StartTime, span.EndTime))),
            await db.Attachments.SumAsync(attachment => (long?)attachment.FileSize, cancellationToken) ?? 0,
            SubscriptionService.Plans.Select(plan => new AdminCountViewModel(plan.Name, plans.GetValueOrDefault(plan.Name))).ToList(),
            subscriptionRows.Where(item => item.Status == SubscriptionStatus.Active).Sum(item => SubscriptionService.Info(item.Plan).MonthlyPrice),
            await db.BillingRecords.Where(record => record.PaidAt >= since).SumAsync(record => (decimal?)record.Amount, cancellationToken) ?? 0,
            months,
            mostActive.Select(item => new AdminCountViewModel(names.GetValueOrDefault(item.WorkspaceId, $"Workspace {item.WorkspaceId}"), item.Count)).ToList());
    }

    public async Task<AdminUsersViewModel> GetUsersAsync(string? search, int page, int currentUserId, CancellationToken cancellationToken = default)
    {
        var query = db.Users.AsNoTracking();
        search = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        if (search is not null)
            query = query.Where(user => user.FullName.Contains(search) || (user.Email != null && user.Email.Contains(search)));

        var total = await query.CountAsync(cancellationToken);
        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)UsersPageSize));
        page = Math.Clamp(page, 1, totalPages);
        var rows = await query.OrderBy(user => user.FullName).ThenBy(user => user.Id)
            .Skip((page - 1) * UsersPageSize).Take(UsersPageSize)
            .Select(user => new
            {
                user.Id, user.FullName, user.Email, user.EmailConfirmed, user.LockoutEnd,
                Workspace = user.workSpaces == null ? null : user.workSpaces.Name,
                Owned = user.OwnedWorkspaces.Count
            })
            .ToListAsync(cancellationToken);
        var ids = rows.Select(row => row.Id).ToList();
        var roles = (await (from link in db.UserRoles
                            join role in db.Roles on link.RoleId equals role.Id
                            where ids.Contains(link.UserId)
                            select new { link.UserId, role.Name }).ToListAsync(cancellationToken))
            .GroupBy(item => item.UserId)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<string>)group.Select(item => item.Name!).Order().ToList());

        return new AdminUsersViewModel(rows.Select(row => new AdminUserRowViewModel(
                row.Id, row.FullName, row.Email ?? string.Empty, row.EmailConfirmed, roles.GetValueOrDefault(row.Id, []),
                row.Workspace, row.Owned, row.LockoutEnd > DateTimeOffset.UtcNow,
                row.Email?.EndsWith(DeletedEmailSuffix, StringComparison.OrdinalIgnoreCase) == true)).ToList(),
            search, page, totalPages, total, currentUserId);
    }

    public async Task<AdminUserActionResult> ApplyAsync(int userId, AdminUserAction action, int currentUserId)
    {
        if (userId == currentUserId) return AdminUserActionResult.NotAllowed; // Admins never lock or demote themselves.
        var user = await userManager.FindByIdAsync(userId.ToString(CultureInfo.InvariantCulture));
        if (user is null) return AdminUserActionResult.NotFound;
        if (user.Email?.EndsWith(DeletedEmailSuffix, StringComparison.OrdinalIgnoreCase) == true) return AdminUserActionResult.NotAllowed;

        IdentityResult result;
        switch (action)
        {
            case AdminUserAction.MakeAdmin:
                result = await SystemRoles.SetRoleAsync(userManager, user, SystemRoles.Admin);
                break;
            case AdminUserAction.RemoveAdmin:
                if (!await userManager.IsInRoleAsync(user, SystemRoles.Admin)) return AdminUserActionResult.NotAllowed;
                result = await SystemRoles.SetRoleAsync(userManager, user, SystemRoles.User);
                break;
            case AdminUserAction.Lock:
                await userManager.SetLockoutEnabledAsync(user, true);
                result = await userManager.SetLockoutEndDateAsync(user, DateTimeOffset.MaxValue);
                // A new security stamp signs the person out of every browser.
                if (result.Succeeded) result = await userManager.UpdateSecurityStampAsync(user);
                break;
            case AdminUserAction.Unlock:
                result = await userManager.SetLockoutEndDateAsync(user, null);
                if (result.Succeeded) result = await userManager.ResetAccessFailedCountAsync(user);
                break;
            default:
                return AdminUserActionResult.NotAllowed;
        }

        return result.Succeeded ? AdminUserActionResult.Done : AdminUserActionResult.Failed;
    }

    public async Task<AdminTeamsViewModel> GetTeamsAsync(int? workspaceId, CancellationToken cancellationToken = default)
    {
        var teams = await db.Teams.AsNoTracking()
            .Where(team => workspaceId == null || team.WorkspaceId == workspaceId)
            .OrderBy(team => team.Workspace.Name).ThenBy(team => team.Name)
            .Select(team => new AdminTeamRowViewModel(team.Id, team.Name, team.Description, team.Workspace.Name, team.CreatedAt,
                team.TeamMembers.OrderBy(link => link.User.FullName).Select(link => link.User.FullName).ToList()))
            .ToListAsync(cancellationToken);
        return new AdminTeamsViewModel(teams, await GetWorkspaceOptionsAsync(cancellationToken), workspaceId);
    }

    public Task<List<AdminOptionViewModel>> GetWorkspaceOptionsAsync(CancellationToken cancellationToken = default) =>
        db.WorkSpaces.AsNoTracking().OrderBy(item => item.Name).ThenBy(item => item.Id)
            .Select(item => new AdminOptionViewModel(item.Id, item.Name)).ToListAsync(cancellationToken);

    public async Task<AdminSubscriptionsViewModel> GetSubscriptionsAsync(CancellationToken cancellationToken = default)
    {
        var workspaces = await db.WorkSpaces.AsNoTracking().OrderBy(item => item.Name).ThenBy(item => item.Id)
            .Select(item => item.Id).ToListAsync(cancellationToken);
        var rows = new List<AdminSubscriptionRowViewModel>();
        foreach (var id in workspaces) rows.Add((await GetSubscriptionRowAsync(id, cancellationToken))!);
        var revenue = rows.Where(row => row.Status == SubscriptionStatus.Active).Sum(row => SubscriptionService.Info(row.Plan).MonthlyPrice);
        return new AdminSubscriptionsViewModel(rows, revenue);
    }

    public async Task<AdminBillingViewModel?> GetBillingAsync(int workspaceId, CancellationToken cancellationToken = default)
    {
        var row = await GetSubscriptionRowAsync(workspaceId, cancellationToken);
        if (row is null) return null;
        var payments = await db.BillingRecords.AsNoTracking().Where(record => record.WorkspaceId == workspaceId)
            .OrderByDescending(record => record.PaidAt).ThenByDescending(record => record.Id)
            .Select(record => new AdminPaymentViewModel(record.PaidAt, record.Amount, record.Currency, record.Description, record.RecordedByUser.FullName))
            .ToListAsync(cancellationToken);
        var notes = (await subscriptions.FindAsync(workspaceId, cancellationToken))?.Notes;
        return new AdminBillingViewModel(row, notes, payments, payments.Sum(payment => payment.Amount));
    }

    private async Task<AdminSubscriptionRowViewModel?> GetSubscriptionRowAsync(int workspaceId, CancellationToken cancellationToken)
    {
        var workspace = await db.WorkSpaces.AsNoTracking().Where(item => item.Id == workspaceId)
            .Select(item => new { item.Id, item.Name, Owner = item.Owner.FullName }).SingleOrDefaultAsync(cancellationToken);
        if (workspace is null) return null;
        var subscription = await subscriptions.FindAsync(workspaceId, cancellationToken);
        return new AdminSubscriptionRowViewModel(workspace.Id, workspace.Name, workspace.Owner,
            subscription?.Plan ?? SubscriptionPlan.Free, subscription?.Status ?? SubscriptionStatus.Active, subscription?.RenewsAt,
            SubscriptionService.EffectivePlan(subscription), await subscriptions.GetUsageAsync(workspaceId, cancellationToken));
    }
}
