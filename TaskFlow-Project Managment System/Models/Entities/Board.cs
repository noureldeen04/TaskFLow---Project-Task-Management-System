namespace TaskFlow_Project_Managment_System.Models.Entities
{
    public class Board
    {
       
            public int Id { get; set; }

            public string Title { get; set; }

            public string? Description { get; set; }

            public int ProjectId { get; set; }
            public Project Project { get; set; }

            public bool IsArchived { get; set; }

            public DateTime? ArchivedAt { get; set; }

            public DateTime CreatedAt { get; set; }

            public ICollection<BoardColumn> Columns { get; set; }= new List<BoardColumn>();

        
    }
}
