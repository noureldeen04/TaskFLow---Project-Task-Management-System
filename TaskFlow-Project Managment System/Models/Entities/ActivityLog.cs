using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Models.Enums;

namespace TaskFlow_Project_Managment_System.Models.Entities
{
    public class ActivityLog
    {
        public int Id { get; set; }

        public int? WorkspaceId { get; set; }
        public WorkSpace? Workspace { get; set; }

        public int? UserId { get; set; }
        public User? User { get; set; }

        public ActivityActorType ActorType { get; set; }
        public string? ActorName { get; set; }

        public ActivityEntityType EntityType { get; set; }
        public int EntityId { get; set; }

        public ActivityActionType ActionType { get; set; }
        public string Description { get; set; } = string.Empty;

        public string? OldValues { get; set; }
        public string? NewValues { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}