namespace TaskFlow_Project_Managment_System.Models.Entities
{
    public class TaskLabel
    {

        public int TaskId { get; set; }
        public AllTask tasks { get; set; } = null!;

        public int LabelId { get; set; }
        public Label labels { get; set; } = null!;

    }
}
