using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Models.Enums;

using Microsoft.AspNetCore.Identity;

namespace TaskFlow_Project_Managment_System.Models
{
    public class User : IdentityUser<int>
    {

        public string FullName { get; set; } = string.Empty;

        public int? WorkspaceId { get; set; }
        public WorkSpace? workSpaces { get; set; }

        public ICollection<WorkSpace> OwnedWorkspaces { get; set; }
            = new List<WorkSpace>();

        public ICollection<Project> CreatedProjects { get; set; }
            = new List<Project>();

        public ICollection<AllTask> CreatedTasks { get; set; }
            = new List<AllTask>();

        public ICollection<TaskAssignee> TaskAssignments { get; set; }
            = new List<TaskAssignee>();
        
         public ICollection<TimeEntry> TimeEntries { get; set; }
        = new List<TimeEntry>();   

        public ICollection<Comments> comments { get; set; }
            = new List<Comments>();

        public ICollection<TeamMember> TeamMemberships { get; set; }
            = new List<TeamMember>();

        public WorkspaceRole WorkspaceRole { get; set; }
            = WorkspaceRole.Member;

        public ICollection<Attachment> UploadedAttachments { get; set; }
            = new List<Attachment>();

        public ICollection<CommentReply> CommentReplies { get; set; }
            = new List<CommentReply>();

        public ICollection<ActivityLog> ActivityLogs { get; set; }
            = new List<ActivityLog>();
    }
}