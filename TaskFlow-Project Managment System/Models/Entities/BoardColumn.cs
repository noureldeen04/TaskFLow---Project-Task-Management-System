using static TaskFlow_Project_Managment_System.Models.Enums.TaskStatus;

namespace TaskFlow_Project_Managment_System.Models.Entities
{
    public class BoardColumn
    {
        public int Id { get; set; }

        public string Title { get; set; } =string.Empty;

        public int Order { get; set; }

        public Taskstatus Status { get; set; }

        public int BoardId { get; set; }
        public Board Board { get; set; } = null!;

        public bool IsArchived { get; set; }
        public DateTime? ArchivedAt { get; set; }

        public ICollection<AllTask> Tasks { get; set; }  = new List<AllTask>();


    }
}
