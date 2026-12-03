namespace TaskFlow_Project_Managment_System.Models.Entities
{
    public class Attachment
    {

        public int Id { get; set; }

        public int TaskId { get; set; }

        public AllTask Task { get; set; } = null!;

        public int UploadedByUserId { get; set; }

        public User UploadedByUser { get; set; } = null!;

        // Original filename shown to the user
        public string FileName { get; set; } = string.Empty;

        // Unique name used for physical storage
        public string StoredFileName { get; set; } = string.Empty;

        // Storage location or identifier
        public string StorageKey { get; set; } = string.Empty;

        public string ContentType { get; set; } = string.Empty;

        public long FileSize { get; set; }

        public DateTime UploadedAt { get; set; } = DateTime.UtcNow;

    }
}
