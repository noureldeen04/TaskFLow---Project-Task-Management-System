namespace TaskFlow_Project_Managment_System.Models.Entities
{
    public class TaskAssignee
    {
        public int TaskId { get; set; }
        public AllTask Task { get; set; } = null!;

        public int UserId { get; set; }
        public User User { get; set; } = null!;

        public DateTime AssignedAt { get; set; }
       /* Relationship:
        - One Task can have multiple assignees.
        - One User can be assigned to multiple tasks.
        */
    }
}
