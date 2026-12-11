using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Models.Enums;

namespace TaskFlow_Project_Managment_System.Services;

public sealed class ActivityLogService(
    WorkFlowContext db,
    WorkspaceAccessService workspaceAccess)
{
    public async Task<ActivityLog> QueueAsync(
        int? workspaceId,
        ActivityEntityType entityType,
        int entityId,
        ActivityActionType actionType,
        string description,
        string? oldValues = null,
        string? newValues = null)
    {
        var user = await workspaceAccess.GetCurrentUserAsync();
        var safeDescription = description.Trim();

        if (safeDescription.Length > 1000)
        {
            safeDescription = safeDescription[..1000];
        }

        var activity = new ActivityLog
        {
            WorkspaceId = workspaceId,
            UserId = user?.Id,
            ActorType = user is null
                ? ActivityActorType.System
                : ActivityActorType.User,
            ActorName = user?.FullName,
            EntityType = entityType,
            EntityId = entityId,
            ActionType = actionType,
            Description = safeDescription,
            OldValues = oldValues,
            NewValues = newValues,
            CreatedAt = DateTime.UtcNow
        };
        db.ActivityLogs.Add(activity);
        return activity;
    }
}
