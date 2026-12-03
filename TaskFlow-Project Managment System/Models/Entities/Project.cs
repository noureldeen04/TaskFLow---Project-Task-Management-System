using TaskFlow_Project_Managment_System.Models.Entities;

using TaskFlow_Project_Managment_System.Models.Enums;

namespace TaskFlow_Project_Managment_System.Models
{
    public class Project
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Description { get; set; }
        public ProjectTemplate Template { get; set; } = ProjectTemplate.Basic;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;



        public int WorkspaceId { get; set; } // FK From Workspace 
        public WorkSpace workSpaces { get; set; } = null!;//workspace navigation



        public int CreatedByUserId { get; set; } // FK From User 
        public User Users { get; set; } = null!;// user navigation

        public ICollection<AllTask> ProjectTasks { get; set; } = new List<AllTask>();

        public ProjectPermissionSettings? PermissionSettings { get; set; }

        public ICollection<Board> Boards { get; set; } = new List<Board>();

        public ICollection<Label> Labels { get; set; }  = new List<Label>();
        public ICollection<CustomField> CustomFields { get; set; } = new List<CustomField>();


        //Archive
        public bool IsArchived { get; set; } = false;

        public DateTime? ArchivedAt { get; set; }

        public int? ArchivedByUserId { get; set; }
    }
}
