namespace TaskFlow_Project_Managment_System.Models.ViewModels;

public sealed record TaskDiscussionViewModel(int TaskId, bool CanPost, int? ActorId, bool CanModerate,
    IReadOnlyList<DiscussionEntryViewModel> Entries);

public sealed record DiscussionEntryViewModel(int Id, int AuthorId, string AuthorName, DateTime CreatedAt,
    DateTime? UpdatedAt, string StoredContent, IReadOnlyList<DiscussionEntryViewModel> Replies);

public sealed record DiscussionPostModel(int TaskId, int CommentId, int ReplyId, string? Content, bool IsRichText);

public sealed record MentionMember(int Id, string Name);
