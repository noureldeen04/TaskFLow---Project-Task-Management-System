namespace TaskFlow_Project_Managment_System.Models.Entities
{
    public class CommentReply
    {

        public int Id { get; set; }

        public int CommentId { get; set; }

        public Comments Comment { get; set; } = null!;

        public int UserId { get; set; }

        public User User { get; set; } = null!;

        public string Content { get; set; } = string.Empty;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAt { get; set; }

    }
}
