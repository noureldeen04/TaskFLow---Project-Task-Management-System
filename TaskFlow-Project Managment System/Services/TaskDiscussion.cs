using System.Globalization;
using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Models.Enums;
using TaskFlow_Project_Managment_System.Models.ViewModels;

namespace TaskFlow_Project_Managment_System.Services;

public enum DiscussionAction { AddComment, EditComment, DeleteComment, AddReply, EditReply, DeleteReply }
public enum DiscussionResult { Success, NotFound, Forbidden, InvalidContent }

public sealed class TaskDiscussion(WorkFlowContext db, TaskBL tasks, WorkspaceAccessService workspaceAccess,
    DiscussionContent content, NotificationService notificationService, ActivityLogService activityLog, ILogger<TaskDiscussion> logger)
{
    public async Task<TaskDiscussionViewModel> GetAsync(AllTask task)
    {
        var actor = await workspaceAccess.GetCurrentUserIdAsync();
        var workspace = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var canPost = actor is not null && workspace is not null && !task.IsArchived && !task.projects.IsArchived &&
            !task.BoardColumn.IsArchived && !task.BoardColumn.Board.IsArchived;
        var canModerate = canPost && (await workspaceAccess.GetAccessAsync(workspace!.Value))?.IsOwnerOrAdmin == true;
        var entries = task.comments.OrderBy(comment => comment.CreatedAt).ThenBy(comment => comment.Id)
            .Select(comment => new DiscussionEntryViewModel(comment.Id, comment.UserId, comment.User.FullName,
                comment.CreatedAt, comment.UpdatedAt, comment.Content, comment.Replies
                    .OrderBy(reply => reply.CreatedAt).ThenBy(reply => reply.Id)
                    .Select(reply => new DiscussionEntryViewModel(reply.Id, reply.UserId, reply.User.FullName,
                        reply.CreatedAt, reply.UpdatedAt, reply.Content, [])).ToList())).ToList();
        return new(task.Id, canPost, actor, canModerate, entries);
    }

    public async Task<IReadOnlyList<MentionMember>?> FindMembersAsync(int taskId, string? query, CancellationToken cancellationToken)
    {
        var workspace = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var actor = await workspaceAccess.GetCurrentUserIdAsync();
        if (workspace is null || actor is null || !await tasks.ActiveTasks(workspace).AnyAsync(task => task.Id == taskId, cancellationToken))
            return null;

        var search = query?.Trim() ?? "";
        if (search.Length > 100) return [];
        return await tasks.EligibleUsers(workspace).AsNoTracking()
            .Where(user => user.FullName.Contains(search))
            .OrderBy(user => user.FullName).ThenBy(user => user.Id).Take(12)
            .Select(user => new MentionMember(user.Id, user.FullName)).ToListAsync(cancellationToken);
    }

    public async Task<DiscussionResult> ExecuteAsync(DiscussionAction action, DiscussionPostModel form, string taskUrl,
        CancellationToken cancellationToken)
    {
        var actor = await workspaceAccess.GetCurrentUserAsync();
        if (actor is null || await workspaceAccess.GetSelectedWorkspaceIdAsync() is not int workspace)
            return DiscussionResult.NotFound;

        var task = await tasks.ActiveTasks(workspace).AsNoTracking().Where(task => task.Id == form.TaskId)
            .Select(task => new { task.Title }).SingleOrDefaultAsync(cancellationToken);
        if (task is null) return DiscussionResult.NotFound;

        Comments? comment = null;
        if (action != DiscussionAction.AddComment)
        {
            comment = await db.Comments.SingleOrDefaultAsync(comment => comment.Id == form.CommentId &&
                comment.TaskId == form.TaskId, cancellationToken);
            if (comment is null) return DiscussionResult.NotFound;
        }

        CommentReply? reply = null;
        if (action is DiscussionAction.EditReply or DiscussionAction.DeleteReply)
        {
            reply = await db.CommentReplies.SingleOrDefaultAsync(reply => reply.Id == form.ReplyId &&
                reply.CommentId == form.CommentId, cancellationToken);
            if (reply is null) return DiscussionResult.NotFound;
        }

        var authorId = reply?.UserId ?? comment?.UserId;
        if (action is DiscussionAction.DeleteComment or DiscussionAction.DeleteReply)
        {
            if (actor.Id != authorId && (await workspaceAccess.GetAccessAsync(workspace))?.IsOwnerOrAdmin != true)
                return DiscussionResult.Forbidden;
            if (reply is null)
            {
                await activityLog.QueueAsync(workspace, ActivityEntityType.Comment, comment!.Id, ActivityActionType.Deleted,
                    $"A comment was deleted from task #{form.TaskId}: {content.PlainText(comment.Content)}");
                db.Comments.Remove(comment!);
            }
            else
            {
                await activityLog.QueueAsync(workspace, ActivityEntityType.CommentReply, reply.Id, ActivityActionType.Deleted,
                    $"A reply was deleted from task #{form.TaskId}: {content.PlainText(reply.Content)}");
                db.CommentReplies.Remove(reply);
            }
            await db.SaveChangesAsync(cancellationToken);
            return DiscussionResult.Success;
        }
        if ((action is DiscussionAction.EditComment or DiscussionAction.EditReply) && actor.Id != authorId)
            return DiscussionResult.Forbidden;

        var stored = await content.PrepareAsync(form.Content, form.IsRichText, ids => tasks.EligibleUsers(workspace)
            .AsNoTracking().Where(user => ids.Contains(user.Id))
            .ToDictionaryAsync(user => user.Id, user => user.FullName, cancellationToken));
        if (stored is null) return DiscussionResult.InvalidContent;

        var previous = reply?.Content ?? (action == DiscussionAction.EditComment ? comment?.Content : null);
        var mentioned = content.MentionIds(stored).Except(content.MentionIds(previous ?? "")).ToHashSet();
        var parentAuthor = action == DiscussionAction.AddReply ? comment!.UserId : (int?)null;
        var candidateIds = new HashSet<int>(mentioned);
        if (parentAuthor.HasValue) candidateIds.Add(parentAuthor.Value);
        candidateIds.Remove(actor.Id);
        var recipients = candidateIds.Count == 0 ? [] : await tasks.EligibleUsers(workspace).AsNoTracking()
            .Where(user => candidateIds.Contains(user.Id)).Select(user => user.Id).ToListAsync(cancellationToken);

        var now = DateTime.UtcNow;
        switch (action)
        {
            case DiscussionAction.AddComment:
                comment = new Comments { TaskId = form.TaskId, Content = stored, CreatedAt = now, UserId = actor.Id };
                db.Comments.Add(comment);
                await db.SaveChangesAsync(cancellationToken);
                await activityLog.QueueAsync(workspace, ActivityEntityType.Comment, comment.Id, ActivityActionType.Added,
                    $"A comment was added to task #{form.TaskId}: {content.PlainText(stored)}");
                break;
            case DiscussionAction.AddReply:
                reply = new CommentReply { CommentId = form.CommentId, Content = stored, CreatedAt = now, UserId = actor.Id };
                db.CommentReplies.Add(reply);
                await db.SaveChangesAsync(cancellationToken);
                await activityLog.QueueAsync(workspace, ActivityEntityType.CommentReply, reply.Id, ActivityActionType.Added,
                    $"A reply was added to task #{form.TaskId}: {content.PlainText(stored)}");
                break;
            case DiscussionAction.EditComment:
                comment!.Content = stored;
                comment.UpdatedAt = now;
                await activityLog.QueueAsync(workspace, ActivityEntityType.Comment, comment.Id, ActivityActionType.Updated,
                    $"A comment was edited on task #{form.TaskId}: {content.PlainText(stored)}");
                break;
            case DiscussionAction.EditReply:
                reply!.Content = stored;
                reply.UpdatedAt = now;
                await activityLog.QueueAsync(workspace, ActivityEntityType.CommentReply, reply.Id, ActivityActionType.Updated,
                    $"A reply was edited on task #{form.TaskId}: {content.PlainText(stored)}");
                break;
        }

        if (recipients.Count == 0)
        {
            await db.SaveChangesAsync(cancellationToken);
            return DiscussionResult.Success;
        }

        var notificationsToSend = new List<Notification>();
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            await db.SaveChangesAsync(cancellationToken);
            var anchor = reply is null ? $"comment-{comment!.Id}" : $"reply-{reply.Id}";
            foreach (var recipient in recipients)
            {
                var isMention = mentioned.Contains(recipient);
                notificationsToSend.Add(notificationService.Create(
                    recipient,
                    workspace,
                    isMention ? "You were mentioned" : "New reply to your comment",
                    isMention ? $"{actor.FullName} mentioned you on {task.Title}." :
                        $"{actor.FullName} replied to your comment on {task.Title}.",
                    isMention ? "TaskMention" : "TaskReply",
                    $"{taskUrl}#{anchor}"));
            }
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        foreach (var notification in notificationsToSend)
            await notificationService.SendToUserAsync(notification);

        return DiscussionResult.Success;
    }
}