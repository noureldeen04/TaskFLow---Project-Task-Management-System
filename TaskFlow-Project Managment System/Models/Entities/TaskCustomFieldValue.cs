namespace TaskFlow_Project_Managment_System.Models.Entities
{
    public class TaskCustomFieldValue
    {

        public int Id { get; set; }

        public int TaskId { get; set; }

        public AllTask Task { get; set; } = null!;

        public int CustomFieldId { get; set; }

        public CustomField CustomField { get; set; } = null!;

        public string? Value { get; set; }


    }
}
