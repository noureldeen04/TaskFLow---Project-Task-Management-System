namespace TaskFlow_Project_Managment_System.Models.ViewModels;

public sealed record DiscussionComposerViewModel(
    int TaskId,
    string Action,
    string Key,
    string Label,
    string ButtonText,
    int? CommentId = null,
    int? ReplyId = null,
    string? StoredContent = null);

public sealed record DiscussionEntryDisplayViewModel(
    TaskDiscussionViewModel Discussion,
    DiscussionEntryViewModel Entry,
    int? ParentCommentId = null);
