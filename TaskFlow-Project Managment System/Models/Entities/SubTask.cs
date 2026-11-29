namespace TaskFlow_Project_Managment_System.Models.Entities
{
    public class SubTask
    {
        public int Id { get; set; }

        public string Title { get; set; } = string.Empty;

        public bool IsCompleted { get; set; }

        public int Position { get; set; }

        public DateTime CreatedAt { get; set; }

        // FK
        public int TaskId { get; set; }

        // Navigation
        public AllTask Task { get; set; } = null!;

    }
}
