using TaskFlow_Project_Managment_System.Models.Entities;
using TeamEntity = TaskFlow_Project_Managment_System.Models.Entities.Team;

namespace TaskFlow_Project_Managment_System.Models
{
    public class WorkSpace
    {
        public int Id { get; set; }

        public string Name { get; set; } = string.Empty;
        public string? Description { get; set; }

        public int OwnerId { get; set; }
        public User Owner { get; set; } = null!;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public ICollection<User> Members { get; set; }
            = new List<User>();

        public ICollection<Project> Projects { get; set; }
            = new List<Project>();

        public ICollection<TeamEntity> Teams { get; set; }
            = new List<TeamEntity>();

        public ICollection<ActivityLog> ActivityLogs { get; set; }
            = new List<ActivityLog>();

        public ICollection<Attachment> Attachments { get; set; }
            = new List<Attachment>();

        public ICollection<WorkspaceInvitation> Invitations { get; set; }
            = new List<WorkspaceInvitation>();
    }
}