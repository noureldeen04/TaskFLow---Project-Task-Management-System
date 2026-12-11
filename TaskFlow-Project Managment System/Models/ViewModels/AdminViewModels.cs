using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Models.Enums;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow_Project_Managment_System.Models.ViewModels;

public sealed record AdminOverviewViewModel(
    int Users, int Admins, int LockedUsers, int UnverifiedUsers,
    int Workspaces, int Teams, int ActiveProjects, int ActiveTasks, int DoneTasks, int OverdueTasks,
    decimal HoursTracked, decimal HoursLast30Days, long StorageBytes,
    IReadOnlyList<AdminCountViewModel> WorkspacesByPlan,
    decimal MonthlyRecurringRevenue, decimal RevenueLast30Days,
    IReadOnlyList<AdminMonthViewModel> Months,
    IReadOnlyList<AdminCountViewModel> MostActiveWorkspaces);

public sealed record AdminCountViewModel(string Name, int Count);

public sealed record AdminMonthViewModel(string Label, int ActivityEvents, decimal HoursTracked);

public sealed record AdminUsersViewModel(
    IReadOnlyList<AdminUserRowViewModel> Users, string? Search, int Page, int TotalPages, int TotalUsers, int CurrentUserId);

public sealed record AdminUserRowViewModel(
    int Id, string FullName, string Email, bool EmailConfirmed, IReadOnlyList<string> Roles, string? Workspace,
    int OwnedWorkspaces, bool IsLocked, bool IsDeleted)
{
    public bool IsAdmin => Roles.Contains(SystemRoles.Admin);
}

public sealed record AdminTeamsViewModel(
    IReadOnlyList<AdminTeamRowViewModel> Teams, IReadOnlyList<AdminOptionViewModel> Workspaces, int? WorkspaceId);

public sealed record AdminTeamRowViewModel(int Id, string Name, string? Description, string Workspace, DateTime CreatedAt, IReadOnlyList<string> Members);

public sealed record AdminOptionViewModel(int Id, string Name);

public sealed record AdminSubscriptionRowViewModel(
    int WorkspaceId, string Workspace, string Owner, SubscriptionPlan Plan, SubscriptionStatus Status, DateTime? RenewsAt,
    PlanInfo Limits, WorkspaceUsage Usage)
{
    public bool OverMembers => Limits.MaxMembers is int max && Usage.Members > max;
    public bool OverProjects => Limits.MaxProjects is int max && Usage.Projects > max;
    public bool OverStorage => Limits.StorageMb is int max && Usage.StorageBytes > (long)max * 1_048_576;
}

public sealed record AdminSubscriptionsViewModel(IReadOnlyList<AdminSubscriptionRowViewModel> Workspaces, decimal MonthlyRecurringRevenue);

public sealed record AdminBillingViewModel(
    AdminSubscriptionRowViewModel Subscription, string? Notes, IReadOnlyList<AdminPaymentViewModel> Payments, decimal TotalPaid);

public sealed record AdminPaymentViewModel(DateTime PaidAt, decimal Amount, string Currency, string Description, string RecordedBy);

public sealed class AdminSettingsViewModel
{
    public bool AllowPublicRegistration { get; set; }

    [System.ComponentModel.DataAnnotations.Range(SystemSettingsService.MinAttachmentSizeMb, SystemSettingsService.MaxAttachmentSizeMb,
        ErrorMessage = "Enter a size between 1 and 95 MB.")]
    public int MaxAttachmentSizeMb { get; set; }

    [System.ComponentModel.DataAnnotations.StringLength(500)]
    public string? MaintenanceMessage { get; set; }

    public SubscriptionPlan DefaultPlan { get; set; }

    public DateTime? UpdatedAt { get; set; }

    public static AdminSettingsViewModel From(SystemSettings settings) => new()
    {
        AllowPublicRegistration = settings.AllowPublicRegistration,
        MaxAttachmentSizeMb = settings.MaxAttachmentSizeMb,
        MaintenanceMessage = settings.MaintenanceMessage,
        DefaultPlan = settings.DefaultPlan,
        UpdatedAt = settings.UpdatedAt
    };
}

public sealed record AdminExportViewModel(IReadOnlyList<AdminOptionViewModel> Workspaces);
