using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Models.Enums;

namespace TaskFlow_Project_Managment_System.Services;

/// <summary>A plan's price and limits. A null limit means unlimited.</summary>
public sealed record PlanInfo(SubscriptionPlan Plan, string Name, decimal MonthlyPrice, int? MaxMembers, int? MaxProjects, int? StorageMb);

public sealed record WorkspaceUsage(int Members, int PendingInvitations, int Projects, long StorageBytes);

/// <summary>
/// Workspace plans and their limits. No payments are processed: Admins assign plans and record payments by hand.
/// A workspace without a subscription row is on Free. Past-due and cancelled subscriptions fall back to Free limits.
/// </summary>
public sealed class SubscriptionService(WorkFlowContext db)
{
    public static readonly IReadOnlyList<PlanInfo> Plans =
    [
        new(SubscriptionPlan.Free, "Free", 0m, MaxMembers: 5, MaxProjects: 3, StorageMb: 500),
        new(SubscriptionPlan.Pro, "Pro", 29m, MaxMembers: 25, MaxProjects: 50, StorageMb: 10_240),
        new(SubscriptionPlan.Business, "Business", 99m, MaxMembers: null, MaxProjects: null, StorageMb: null)
    ];

    public static PlanInfo Info(SubscriptionPlan plan) => Plans.SingleOrDefault(item => item.Plan == plan) ?? Plans[0];

    public static string StatusName(SubscriptionStatus status) => status switch
    {
        SubscriptionStatus.PastDue => "Past due",
        _ => status.ToString()
    };

    /// <summary>The limits that apply right now.</summary>
    public static PlanInfo EffectivePlan(WorkspaceSubscription? subscription) =>
        subscription is null || subscription.Status is SubscriptionStatus.PastDue or SubscriptionStatus.Cancelled
            ? Info(SubscriptionPlan.Free)
            : Info(subscription.Plan);

    public Task<WorkspaceSubscription?> FindAsync(int workspaceId, CancellationToken cancellationToken = default) =>
        db.WorkspaceSubscriptions.AsNoTracking().SingleOrDefaultAsync(item => item.WorkspaceId == workspaceId, cancellationToken);

    public async Task<WorkspaceUsage> GetUsageAsync(int workspaceId, CancellationToken cancellationToken = default)
    {
        var ownerId = await db.WorkSpaces.Where(workspace => workspace.Id == workspaceId)
            .Select(workspace => workspace.OwnerId).SingleOrDefaultAsync(cancellationToken);
        var cutoff = DateTime.UtcNow.AddDays(-7);
        return new WorkspaceUsage(
            await db.Users.CountAsync(user => user.WorkspaceId == workspaceId || user.Id == ownerId, cancellationToken),
            await db.WorkspaceInvitations.CountAsync(invitation => invitation.WorkspaceId == workspaceId &&
                invitation.Status == WorkspaceInvitationService.Pending && invitation.CreatedAt > cutoff, cancellationToken),
            await db.Projects.CountAsync(project => project.WorkspaceId == workspaceId && !project.IsArchived, cancellationToken),
            await db.Attachments.Where(attachment => attachment.Task.projects.WorkspaceId == workspaceId)
                .SumAsync(attachment => (long?)attachment.FileSize, cancellationToken) ?? 0);
    }

    /// <summary>Null when another active project fits the plan, otherwise the reason it does not.</summary>
    public async Task<string?> CheckProjectLimitAsync(int workspaceId, CancellationToken cancellationToken = default)
    {
        var plan = EffectivePlan(await FindAsync(workspaceId, cancellationToken));
        if (plan.MaxProjects is not int max) return null;
        var projects = await db.Projects.CountAsync(project => project.WorkspaceId == workspaceId && !project.IsArchived, cancellationToken);
        return projects < max ? null
            : $"The {plan.Name} plan allows {max} active projects. Archive a project or ask an administrator to upgrade the plan.";
    }

    /// <summary>Null when one more member (counting pending invitations) fits the plan.</summary>
    public async Task<string?> CheckMemberLimitAsync(int workspaceId, CancellationToken cancellationToken = default)
    {
        var plan = EffectivePlan(await FindAsync(workspaceId, cancellationToken));
        if (plan.MaxMembers is not int max) return null;
        var usage = await GetUsageAsync(workspaceId, cancellationToken);
        return usage.Members + usage.PendingInvitations < max ? null
            : $"The {plan.Name} plan allows {max} members, including pending invitations. Ask an administrator to upgrade the plan.";
    }

    /// <summary>Null when a file of this size fits the workspace's storage.</summary>
    public async Task<string?> CheckStorageAsync(int workspaceId, long extraBytes, CancellationToken cancellationToken = default)
    {
        var plan = EffectivePlan(await FindAsync(workspaceId, cancellationToken));
        if (plan.StorageMb is not int maxMb) return null;
        var used = await db.Attachments.Where(attachment => attachment.Task.projects.WorkspaceId == workspaceId)
            .SumAsync(attachment => (long?)attachment.FileSize, cancellationToken) ?? 0;
        return used + extraBytes <= (long)maxMb * 1_048_576 ? null
            : $"This workspace has used its {FormatStorage(maxMb)} of attachment storage on the {plan.Name} plan.";
    }

    /// <summary>Adds the default-plan subscription for a new workspace (saved with the caller's SaveChanges).</summary>
    public void AddForNewWorkspace(int workspaceId, SubscriptionPlan plan) =>
        db.WorkspaceSubscriptions.Add(new WorkspaceSubscription
        {
            WorkspaceId = workspaceId,
            Plan = plan,
            Status = SubscriptionStatus.Active,
            StartedAt = DateTime.UtcNow,
            RenewsAt = plan == SubscriptionPlan.Free ? null : DateTime.UtcNow.AddMonths(1)
        });

    public async Task<bool> UpdateAsync(int workspaceId, SubscriptionPlan plan, SubscriptionStatus status, DateTime? renewsAt,
        string? notes, CancellationToken cancellationToken = default)
    {
        if (!await db.WorkSpaces.AnyAsync(workspace => workspace.Id == workspaceId, cancellationToken)) return false;
        var subscription = await db.WorkspaceSubscriptions.SingleOrDefaultAsync(item => item.WorkspaceId == workspaceId, cancellationToken);
        if (subscription is null)
        {
            subscription = new WorkspaceSubscription { WorkspaceId = workspaceId, StartedAt = DateTime.UtcNow };
            db.WorkspaceSubscriptions.Add(subscription);
        }
        else if (subscription.Plan != plan)
        {
            subscription.StartedAt = DateTime.UtcNow;
        }

        subscription.Plan = plan;
        subscription.Status = status;
        subscription.RenewsAt = renewsAt is null ? null : DateTime.SpecifyKind(renewsAt.Value.Date, DateTimeKind.Utc);
        subscription.Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        subscription.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> AddPaymentAsync(int workspaceId, decimal amount, string description, DateTime paidAt,
        int recordedByUserId, CancellationToken cancellationToken = default)
    {
        if (!await db.WorkSpaces.AnyAsync(workspace => workspace.Id == workspaceId, cancellationToken)) return false;
        db.BillingRecords.Add(new BillingRecord
        {
            WorkspaceId = workspaceId,
            Amount = Math.Round(amount, 2),
            Currency = "USD",
            Description = description.Trim(),
            PaidAt = DateTime.SpecifyKind(paidAt.Date, DateTimeKind.Utc),
            RecordedByUserId = recordedByUserId
        });
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public static string FormatStorage(int megabytes) =>
        megabytes >= 1024 ? $"{megabytes / 1024d:0.#} GB" : $"{megabytes} MB";

    public static string FormatBytes(long bytes) => bytes switch
    {
        >= 1_073_741_824 => $"{bytes / 1_073_741_824d:0.##} GB",
        >= 1_048_576 => $"{bytes / 1_048_576d:0.#} MB",
        >= 1024 => $"{bytes / 1024d:0} KB",
        _ => $"{bytes} B"
    };
}
