namespace TaskFlow_Project_Managment_System.Models.Entities
{
    public class BoardColumn
    {
        public int Id { get; set; }

        public string Title { get; set; }

        public int Order { get; set; }

        public int BoardId { get; set; }
        public Board Board { get; set; }

        public bool IsArchived { get; set; }

        public ICollection<AllTask> Tasks { get; set; }  = new List<AllTask>();


    }
}
