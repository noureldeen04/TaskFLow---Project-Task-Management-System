namespace TaskFlow_Project_Managment_System.Models.Entities
{
    public class TimeEntry
    {
        public int Id { get; set; }

        // Task relationship
        public int TaskId { get; set; }
        public AllTask Task { get; set; } = null!;

        // User relationship
        public int UserId { get; set; }
        public User User { get; set; } = null!;

        public DateTime StartTime { get; set; }

        public DateTime? EndTime { get; set; }

        public string? Description { get; set; }

        public bool IsManualEntry { get; set; } = false;

    }
}
