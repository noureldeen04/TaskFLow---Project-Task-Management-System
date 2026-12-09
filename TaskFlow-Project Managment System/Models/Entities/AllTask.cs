using static TaskFlow_Project_Managment_System.Models.Enums.TaskPriority;

namespace TaskFlow_Project_Managment_System.Models.Entities
{
    public class AllTask
    {
        public int Id { get; set; }
        public string Title { get; set; } = string.Empty;
        public string? Description { get; set; }

        public int ProjectId { get; set; }//FK From Project
        public Project projects { get; set; } = null!;// project nav


        public int BoardColumnId { get; set; }
        public BoardColumn BoardColumn { get; set; }

        public int Position { get; set; }

        public int CreatedByUserId { get; set; }// Fk From User
        public User CreatedByUser { get; set; } = null!;//user nav


        //public int? TaskAssignee { get; set; }//FK From User

        public Taskpriority Priority { get; set; }


        public decimal? EstimatedTime { get; set; }

        public DateTime? DueDate { get; set; } // Optional: not every task has a deadline.

        public ICollection<TaskAssignee> TaskAssignees { get; set; } = new List<TaskAssignee>();

        public ICollection<SubTask> subtasks { get; set; } = new List<SubTask>();

        public ICollection<TaskLabel> TaskLabels { get; set; } = new List<TaskLabel>();//just junction configuration
        public ICollection<TaskCustomFieldValue> customFieldValues { get; set; } = new List<TaskCustomFieldValue>();
        public ICollection<Comments> comments { get; set; } = new List<Comments>();
        public ICollection<Attachment> Attachments { get; set; }= new List<Attachment>();



        //Archive
        public bool IsArchived { get; set; } = false;
        public DateTime? ArchivedAt { get; set; }
        public int? ArchivedByUserId { get; set; }

        public ICollection<TimeEntry> TimeEntries { get; set; }= new List<TimeEntry>();


    }
}
