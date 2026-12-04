using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Models.Enums;

namespace TaskFlow_Project_Managment_System.Models
{
    public class User
    {

        public int Id { get; set; }

        public string FullName { get; set; } = string.Empty;

        public string Email { get; set; } = string.Empty;

        public int? WorkspaceId { get; set; }
        public WorkSpace? workSpaces { get; set; }



        public ICollection<WorkSpace> OwnedWorkspaces { get; set; } = new List<WorkSpace>();   // "owns"
        public ICollection<Team> Teams { get; set; } = new List<Team>();
        public ICollection<Project> CreatedProjects { get; set; } = new List<Project>();       // "creates"
        public ICollection<AllTask> CreatedTasks { get; set; } = new List<AllTask>();        // "creates"
        public ICollection<TaskAssignee> TaskAssignments { get; set; } = new List<TaskAssignee>();       // "assigned_to"
        public ICollection<Comments> comments { get; set; } = new List<Comments>();
        public ICollection<TeamMember> TeamMemberships { get; set; } = new List<TeamMember>();

        public WorkspaceRole WorkspaceRole { get; set; }= WorkspaceRole.Member;

        public ICollection<Attachment> UploadedAttachments { get; set; }= new List<Attachment>();

        public ICollection<CommentReply> CommentReplies { get; set; }= new List<CommentReply>();

        public ICollection<ActivityLog> ActivityLogs { get; set; }= new List<ActivityLog>();


    }

}
