using TaskFlow_Project_Managment_System.Models.Enums;

namespace TaskFlow_Project_Managment_System.Models.Entities
{
    public class CustomField
    {

        public int Id { get; set; }

        public string Name { get; set; } = string.Empty;

        public CustomFieldType DataType { get; set; }

        public bool IsRequired { get; set; }

        // FK
        public int ProjectId { get; set; }

        // Navigation
        public Project Project { get; set; } = null!;

        public ICollection<TaskCustomFieldValue> TaskCustomFieldValues { get; set; } = new List<TaskCustomFieldValue>();

    }
}
