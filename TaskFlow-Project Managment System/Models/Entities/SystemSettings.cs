using TaskFlow_Project_Managment_System.Models.Enums;

namespace TaskFlow_Project_Managment_System.Models.Entities;

/// <summary>Platform-wide settings edited in the Admin Panel. There is exactly one row (Id = 1).</summary>
public class SystemSettings
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;

    /// <summary>When false, only people with a workspace invitation can create an account.</summary>
    public bool AllowPublicRegistration { get; set; } = true;

    /// <summary>Largest task attachment, in MB.</summary>
    public int MaxAttachmentSizeMb { get; set; } = 10;

    /// <summary>Shown at the top of every page while it is set.</summary>
    public string? MaintenanceMessage { get; set; }

    /// <summary>The plan a new workspace starts on.</summary>
    public SubscriptionPlan DefaultPlan { get; set; } = SubscriptionPlan.Free;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public int? UpdatedByUserId { get; set; }
}
