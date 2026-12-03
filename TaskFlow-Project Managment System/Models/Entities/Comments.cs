namespace TaskFlow_Project_Managment_System.Models.Entities
{
    public class Comments
    {


        public int Id { get; set; }

        public string Content { get; set; } = string.Empty;

        public DateTime CreatedAt { get; set; }

        public DateTime? UpdatedAt { get; set; }

        // FK: Task
        public int TaskId { get; set; }

        public AllTask Task { get; set; } = null!;

        // FK: User who wrote the comment
        public int UserId { get; set; }

        public User User { get; set; } = null!;


        public ICollection<CommentReply> Replies { get; set; }= new List<CommentReply>();

        //Self referencing relationship for replies
        /* public int? ParentCommentId { get; set; }

         public Comments? ParentComment { get; set; }

         public ICollection<Comments> Replies { get; set; }= new List<Comments>();*/

    }
}
