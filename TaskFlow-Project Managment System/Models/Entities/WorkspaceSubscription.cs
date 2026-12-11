using TaskFlow_Project_Managment_System.Models.Enums;

namespace TaskFlow_Project_Managment_System.Models.Entities;

/// <summary>A workspace's plan. A workspace without a row is on the Free plan.</summary>
public class WorkspaceSubscription
{
    public int Id { get; set; }

    public int WorkspaceId { get; set; }
    public WorkSpace WorkSpace { get; set; } = null!;

    public SubscriptionPlan Plan { get; set; } = SubscriptionPlan.Free;
    public SubscriptionStatus Status { get; set; } = SubscriptionStatus.Active;

    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public DateTime? RenewsAt { get; set; }

    public string? Notes { get; set; }

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>A payment recorded by hand in the Admin Panel. No card processing happens in TaskFlow.</summary>
public class BillingRecord
{
    public int Id { get; set; }

    public int WorkspaceId { get; set; }
    public WorkSpace WorkSpace { get; set; } = null!;

    public decimal Amount { get; set; }
    public string Currency { get; set; } = "USD";
    public string Description { get; set; } = string.Empty;
    public DateTime PaidAt { get; set; } = DateTime.UtcNow;

    public int RecordedByUserId { get; set; }
    public User RecordedByUser { get; set; } = null!;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
