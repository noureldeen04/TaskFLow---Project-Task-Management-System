namespace TaskFlow_Project_Managment_System.Models.Entities
{
    public class Label
    {
        public int Id { get; set; }

        public string Name { get; set; } = string.Empty;

        public string Color { get; set; } = "#3B82F6";

        // FK
        public int ProjectId { get; set; }

        // Navigation
        public Project Project { get; set; } = null!;

        public ICollection<TaskLabel> TaskLabels { get; set; } = new List<TaskLabel>();
        

    }
}
