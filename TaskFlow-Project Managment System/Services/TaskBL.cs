using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Models.ViewModels;
using TaskFlow_Project_Managment_System.Models.Enums;
using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using TaskFlow_Project_Managment_System.Hubs;

namespace TaskFlow_Project_Managment_System.Services;

public class TaskBL(
    WorkFlowContext db,
    WorkspaceAccessService workspaceAccess,
    ActivityLogService activityLog,
    AttachmentStorage attachmentStorage,
    NotificationService notificationService,
    IAccountEmailSender emailSender,
    IHubContext<NotificationHub> hub,
    SystemSettingsService systemSettings,
    SubscriptionService subscriptions,
    ILogger<TaskBL> logger)
{

    internal IQueryable<Models.Project> ActiveProjects(int? workspaceId) =>
        db.Projects.Where(project => workspaceId.HasValue &&
            project.WorkspaceId == workspaceId && !project.IsArchived);

    private IQueryable<BoardColumn> ActiveColumns(int? workspaceId, int? projectId = null) =>
        db.BoardColumns.Where(column => workspaceId.HasValue &&
            column.Board.Project.WorkspaceId == workspaceId &&
            (!projectId.HasValue || column.Board.ProjectId == projectId) &&
            !column.IsArchived && !column.Board.IsArchived && !column.Board.Project.IsArchived);

    internal IQueryable<Models.User> EligibleUsers(int? workspaceId) =>
        db.Users.Where(user => workspaceId.HasValue &&
            (user.WorkspaceId == workspaceId || user.OwnedWorkspaces.Any(workspace => workspace.Id == workspaceId)));

    private IQueryable<AllTask> WorkspaceTasks(int? workspaceId) =>
        db.Tasks.Where(task => workspaceId.HasValue && task.projects.WorkspaceId == workspaceId &&
            task.BoardColumn.Board.ProjectId == task.ProjectId);

    public async Task<bool> PopulateChoicesAsync(TaskFormViewModel model)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var projects = ActiveProjects(workspaceId).AsNoTracking();
        if (workspaceId is null || (model.ProjectId != 0 && !await projects.AnyAsync(p => p.Id == model.ProjectId)))
            return false;

        model.Projects = await projects.OrderBy(p => p.Name)
            .Select(p => new SelectListItem(p.Name, p.Id.ToString())).ToListAsync();
        model.Columns = await ActiveColumns(workspaceId, model.ProjectId).AsNoTracking()
            .OrderBy(c => c.Order).Select(c => new SelectListItem(c.Board.Title + " · " + c.Title, c.Id.ToString())).ToListAsync();
        model.Users = model.ProjectId == 0 ? [] : await EligibleUsers(workspaceId).AsNoTracking()
            .OrderBy(u => u.FullName).Select(u => new SelectListItem(u.FullName, u.Id.ToString())).ToListAsync();
        model.Labels = await db.Labels.AsNoTracking().Where(l => l.ProjectId == model.ProjectId &&
                l.Project.WorkspaceId == workspaceId && !l.Project.IsArchived)
            .OrderBy(l => l.Name).Select(l => new SelectListItem(l.Name, l.Id.ToString())).ToListAsync();
        return true;
    }

    public async Task<TaskFormViewModel?> GetEditModelAsync(int id)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var task = await ActiveTasks(workspaceId).AsNoTracking()
            .Include(t => t.TaskAssignees.Where(a => a.User.WorkspaceId == workspaceId ||
                a.User.OwnedWorkspaces.Any(w => w.Id == workspaceId)))
            .Include(t => t.TaskLabels.Where(l => l.labels.ProjectId == l.tasks.ProjectId))
            .FirstOrDefaultAsync(t => t.Id == id);
        if (task is null) return null;
        var model = new TaskFormViewModel
        {
            Id = task.Id,
            Title = task.Title,
            Description = task.Description,
            ProjectId = task.ProjectId,
            BoardColumnId = task.BoardColumnId,
            Priority = (int)task.Priority,
            DueDate = task.DueDate,
            EstimatedTime = task.EstimatedTime,
            AssigneeIds = task.TaskAssignees.Select(a => a.UserId).ToList(),
            LabelIds = task.TaskLabels.Select(l => l.LabelId).ToList(),
            ConcurrencyToken = BuildTaskConcurrencyToken(task)
        };
        return await PopulateChoicesAsync(model) ? model : null;
    }

    public async Task<IReadOnlyList<string>?> SaveAsync(TaskFormViewModel model, bool isEdit)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var actorUserId = await workspaceAccess.GetCurrentUserIdAsync();
        if (workspaceId is null || actorUserId is null) return null;
        var errors = new List<string>();
        var activeTasks = ActiveTasks(workspaceId);
        var task = isEdit
            ? await activeTasks.Include(t => t.TaskAssignees).Include(t => t.TaskLabels).FirstOrDefaultAsync(t => t.Id == model.Id)
            : null;
        if (isEdit && task is null) return null;

        if (isEdit)
        {
            var currentToken = BuildTaskConcurrencyToken(task!);
            if (!string.Equals(model.ConcurrencyToken, currentToken, StringComparison.Ordinal))
                return new List<string> { "This task was changed by someone else. Reload the page and try again." };
        }
        var projectId = isEdit ? task!.ProjectId : model.ProjectId;
        var project = await ActiveProjects(workspaceId).FirstOrDefaultAsync(p => p.Id == projectId);
        if (project is null || !await ActiveColumns(workspaceId, projectId).AnyAsync(c => c.Id == model.BoardColumnId))
            return null;
        if (string.IsNullOrWhiteSpace(model.Title)) errors.Add("Task title is required.");
        else if (model.Title.Length > 200) errors.Add("Task title cannot exceed 200 characters.");
        if (model.Description?.Length > 4000) errors.Add("Task description cannot exceed 4,000 characters.");
        if (!Enum.IsDefined(typeof(TaskPriority.Taskpriority), model.Priority)) errors.Add("Choose a supported task priority.");
        if (model.EstimatedTime is < 0 or > 999999.99m) errors.Add("Estimated time must be between 0 and 999,999.99 hours.");
        if (isEdit && model.ProjectId != projectId) errors.Add("A task cannot change project through the edit form.");
        var assigneeIds = model.AssigneeIds.Distinct().ToList();
        var eligibleUsers = EligibleUsers(workspaceId);

        if (assigneeIds.Count > 0 && await eligibleUsers.CountAsync(u => assigneeIds.Contains(u.Id)) != assigneeIds.Count)
            errors.Add("Assignees must belong to or own the project workspace.");
        if (!isEdit && !await eligibleUsers.AnyAsync(u => u.Id == project.CreatedByUserId))
            errors.Add("This project has no valid workspace creator.");
        if (await db.Labels.CountAsync(l => model.LabelIds.Contains(l.Id) && l.ProjectId == projectId) != model.LabelIds.Distinct().Count())
            errors.Add("Choose labels belonging to this project.");
        if (errors.Count > 0) return errors;

        var previousAssigneeIds = isEdit
            ? task!.TaskAssignees.Select(assignment => assignment.UserId).ToHashSet()
            : new HashSet<int>();
        var nextAssigneeIds = assigneeIds.ToHashSet();
        var previousLabelIds = isEdit
            ? task!.TaskLabels.Select(label => label.LabelId).ToHashSet()
            : new HashSet<int>();
        var nextLabelIds = model.LabelIds.Distinct().ToHashSet();
        var changedFields = new Dictionary<string, (string? OldValue, string? NewValue)>();
        if (isEdit)
        {
            AddChangedField(changedFields, "Title", task!.Title, model.Title.Trim());
            AddChangedField(changedFields, "Description", task.Description, model.Description);
            AddChangedField(changedFields, "Priority", task.Priority.ToString(),
                ((TaskPriority.Taskpriority)model.Priority).ToString());
            AddChangedField(changedFields, "Due date", task.DueDate?.ToString("O"), model.DueDate?.ToString("O"));
            AddChangedField(changedFields, "Estimated time", task.EstimatedTime?.ToString(CultureInfo.InvariantCulture),
                model.EstimatedTime?.ToString(CultureInfo.InvariantCulture));
            if (task.BoardColumnId != model.BoardColumnId)
            {
                var oldColumnName = await db.BoardColumns.Where(column => column.Id == task.BoardColumnId)
                    .Select(column => column.Title).FirstOrDefaultAsync();
                var newColumnName = await db.BoardColumns.Where(column => column.Id == model.BoardColumnId)
                    .Select(column => column.Title).FirstOrDefaultAsync();
                AddChangedField(changedFields, "Status/column", oldColumnName, newColumnName);
            }

            if (!previousLabelIds.SetEquals(nextLabelIds))
            {
                var changedLabelIds = previousLabelIds.Union(nextLabelIds).ToList();
                var labelNames = await db.Labels.Where(label => changedLabelIds.Contains(label.Id))
                    .ToDictionaryAsync(label => label.Id, label => label.Name);
                AddChangedField(changedFields, "Labels",
                    string.Join(", ", previousLabelIds.Order().Select(id => labelNames.GetValueOrDefault(id))),
                    string.Join(", ", nextLabelIds.Order().Select(id => labelNames.GetValueOrDefault(id))));
            }
        }

        var notificationsToSend = new List<Notification>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var oldColumnId = task?.BoardColumnId;
        if (task is null)
        {
            task = new AllTask { ProjectId = projectId, CreatedByUserId = actorUserId.Value };
            db.Tasks.Add(task);
        }
        if (!isEdit || oldColumnId != model.BoardColumnId)
            task.Position = (await activeTasks.Where(t => t.BoardColumnId == model.BoardColumnId)
                .Select(t => (int?)t.Position).MaxAsync() ?? -1) + 1;
        task.Title = model.Title.Trim(); task.Description = model.Description; task.BoardColumnId = model.BoardColumnId;
        task.Priority = (TaskPriority.Taskpriority)model.Priority; task.DueDate = model.DueDate; task.EstimatedTime = model.EstimatedTime;
        if (isEdit) { db.TaskAssignees.RemoveRange(task.TaskAssignees); db.TaskLabels.RemoveRange(task.TaskLabels); }
        await db.SaveChangesAsync();
        if (isEdit && oldColumnId != model.BoardColumnId)
        {
            var oldColumnTasks = await ActiveTasksInColumnAsync(workspaceId, oldColumnId!.Value, task.Id);
            SetTaskPositions(oldColumnTasks);
        }
        foreach (var userId in assigneeIds) db.TaskAssignees.Add(new TaskAssignee { TaskId = task.Id, UserId = userId, AssignedAt = DateTime.UtcNow });
        foreach (var labelId in nextLabelIds) db.TaskLabels.Add(new TaskLabel { TaskId = task.Id, LabelId = labelId });

        var updateActivity = await activityLog.QueueAsync(
            workspaceId,
            ActivityEntityType.Task,
            task.Id,
            isEdit ? ActivityActionType.Updated : ActivityActionType.Created,
            isEdit
                ? changedFields.Count == 0
                    ? $"Task '{task.Title}' was updated."
                    : $"Task '{task.Title}' was updated: {string.Join(", ", changedFields.Keys)}."
                : $"Task '{task.Title}' was created.");


        var addedAssigneeIds = nextAssigneeIds
            .Except(previousAssigneeIds)
            .ToHashSet();

        var removedAssigneeIds = previousAssigneeIds
            .Except(nextAssigneeIds)
            .ToHashSet();

        var changedAssigneeIds = addedAssigneeIds
            .Union(removedAssigneeIds)
            .ToList();

        var assigneeUsers = await db.Users
            .Where(user => changedAssigneeIds.Contains(user.Id))
            .Select(user => new { user.Id, user.FullName, user.Email, user.EmailConfirmed })
            .ToListAsync();

        var assigneeNames = assigneeUsers.ToDictionary(user => user.Id, user => user.FullName);
        var assigneeEmails = assigneeUsers.ToDictionary(user => user.Id, user => (user.Email, user.EmailConfirmed));

        var assignmentEmailsToSend = new List<(string Email, string Subject, string HtmlBody)>();

        foreach (var userId in changedAssigneeIds)
        {
            var assigned = addedAssigneeIds.Contains(userId);
            var assigneeName = assigneeNames.GetValueOrDefault(userId, "a member");

            await activityLog.QueueAsync(
                workspaceId,
                ActivityEntityType.Task,
                task.Id,
                assigned ? ActivityActionType.Assigned : ActivityActionType.Unassigned,
                $"{(assigned ? "Assigned" : "Unassigned")} '{assigneeName}' {(assigned ? "to" : "from")} task '{task.Title}'.",
                assigned ? null : assigneeName,
                assigned ? assigneeName : null);

            if (userId != actorUserId.Value)
            {
                notificationsToSend.Add(notificationService.Create(
                    userId,
                    workspaceId,
                    assigned ? "New task assignment" : "Task assignment removed",
                    assigned
                        ? $"You have been assigned to task '{task.Title}'."
                        : $"You have been removed from task '{task.Title}'.",
                    assigned ? "TaskAssigned" : "TaskUnassigned",
                    $"/Task/Details/{task.Id}"));

                if (assigned && assigneeEmails.TryGetValue(userId, out var emailInfo) &&
                    emailInfo.EmailConfirmed && !string.IsNullOrWhiteSpace(emailInfo.Email))
                {
                    var subject = $"New task assignment: {task.Title}";
                    var htmlBody = $"""
                        <h2>New Task Assignment</h2>
                        <p>You have been assigned to task <strong>{System.Net.WebUtility.HtmlEncode(task.Title)}</strong>.</p>
                        """;
                    assignmentEmailsToSend.Add((emailInfo.Email!, subject, htmlBody));
                }
            }
        }

        if (isEdit && changedFields.Count > 0)
        {
            var existingAssigneesToNotify = previousAssigneeIds
                .Intersect(nextAssigneeIds)
                .Where(userId => userId != actorUserId.Value)
                .ToList();

            foreach (var userId in existingAssigneesToNotify)
            {
                notificationsToSend.Add(notificationService.Create(
                    userId,
                    workspaceId,
                    "Task updated",
                    $"Task '{task.Title}' has been updated.",
                    "TaskUpdated",
                    $"/Task/Details/{task.Id}"));
            }
        }


        if (changedFields.Count > 0)
        {
            updateActivity.OldValues = JsonSerializer.Serialize(changedFields.ToDictionary(
                item => item.Key, item => item.Value.OldValue));
            updateActivity.NewValues = JsonSerializer.Serialize(changedFields.ToDictionary(
                item => item.Key, item => item.Value.NewValue));
        }

        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        var reminderAssigneeIds = addedAssigneeIds.ToHashSet();

        if (isEdit && changedFields.ContainsKey("Due date"))
        {
            reminderAssigneeIds.UnionWith(nextAssigneeIds);
        }

        if (reminderAssigneeIds.Count > 0)
        {
            await SendImmediateDueDateRemindersAsync(
                task,
                reminderAssigneeIds,
                workspaceId.Value);
        }
        foreach (var notification in notificationsToSend)
        {
            await notificationService.SendToUserAsync(notification);
        }

        foreach (var email in assignmentEmailsToSend)
        {
            try
            {
                await emailSender.SendAsync(email.Email, email.Subject, email.HtmlBody);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to send assignment email to {Email} for task {TaskId}.", email.Email, task.Id);
            }
        }

        model.Id = task.Id;
        return errors;
    }

    private async Task SendImmediateDueDateRemindersAsync(
    AllTask task,
    IEnumerable<int> assigneeIds,
    int workspaceId)
    {
        if (!task.DueDate.HasValue)
            return;

        TimeZoneInfo cairoTimeZone;

        try
        {
            cairoTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");
        }
        catch (TimeZoneNotFoundException)
        {
            cairoTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Egypt Standard Time");
        }

        var cairoNow = TimeZoneInfo.ConvertTimeFromUtc(
            DateTime.UtcNow,
            cairoTimeZone);

        var nowLocal = DateTime.SpecifyKind(
            cairoNow,
            DateTimeKind.Unspecified);

        var dueDate = DateTime.SpecifyKind(
            task.DueDate.Value,
            DateTimeKind.Unspecified);

        var remainingTime = dueDate - nowLocal;

        if (remainingTime <= TimeSpan.Zero ||
            remainingTime > TimeSpan.FromHours(24))
        {
            return;
        }

        var relatedUrl = $"/Task/Details/{task.Id}";

        var message =
            $"This task is due on {dueDate:yyyy-MM-dd HH:mm} (Cairo time).";

        var users = await db.Users
            .Where(user => assigneeIds.Contains(user.Id))
            .ToListAsync();

        foreach (var user in users)
        {
            var alreadyNotified = await db.Notifications.AnyAsync(n =>
                n.UserId == user.Id &&
                n.Type == "TaskDueSoon" &&
                n.RelatedUrl == relatedUrl &&
                n.Message == message);

            if (alreadyNotified)
                continue;

            if (user.EmailConfirmed &&
                !string.IsNullOrWhiteSpace(user.Email))
            {
                try
                {
                    var subject = $"Task due soon: {task.Title}";

                    var htmlBody = $"""
                    <h2>Task Due Soon</h2>
                    <p>Your assigned task <strong>{System.Net.WebUtility.HtmlEncode(task.Title)}</strong> is due within the next 24 hours.</p>
                    <p>Due date: {dueDate:dd MMM yyyy, hh:mm tt} (Cairo time)</p>
                    """;

                    await emailSender.SendAsync(
                        user.Email,
                        subject,
                        htmlBody);
                }
                catch (Exception ex)
                {
                    logger.LogError(
                        ex,
                        "Failed to send immediate due date reminder to user {UserId} for task {TaskId}.",
                        user.Id,
                        task.Id);


                }
            }

            var notification = notificationService.Create(
                user.Id,
                workspaceId,
                $"Task due soon: {task.Title}",
                message,
                "TaskDueSoon",
                relatedUrl);

            await db.SaveChangesAsync();

            await notificationService.SendToUserAsync(notification);
        }
    }
    private static void AddChangedField(
        IDictionary<string, (string? OldValue, string? NewValue)> changes,
        string field,
        string? oldValue,
        string? newValue)
    {
        if (!string.Equals(oldValue, newValue, StringComparison.Ordinal))
            changes[field] = (oldValue, newValue);
    }

    public async Task<TaskDetailsData> GetDetailsPageAsync(int id, bool includeArchived = false)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var tasks = includeArchived ? WorkspaceTasks(workspaceId) : ActiveTasks(workspaceId);
        var task = await WithAssignmentsAndLabels(tasks.AsNoTracking(), workspaceId)
            .Include(t => t.projects).ThenInclude(p => p.CustomFields).Include(t => t.BoardColumn).ThenInclude(c => c.Board)
            .Include(t => t.CreatedByUser)
            .Include(t => t.subtasks.OrderBy(s => s.Position))
            .Include(t => t.comments).ThenInclude(c => c.User)
            .Include(t => t.comments).ThenInclude(c => c.Replies).ThenInclude(reply => reply.User)
            .Include(t => t.customFieldValues.Where(v => v.CustomField.ProjectId == v.Task.ProjectId)).ThenInclude(v => v.CustomField)
            .Include(t => t.Attachments).ThenInclude(a => a.UploadedByUser)
            .AsSplitQuery().FirstOrDefaultAsync(t => t.Id == id);
        if (task is null || task.IsArchived) return new(task, [], []);

        var projects = await ActiveProjects(workspaceId).AsNoTracking().OrderBy(p => p.Name).ToListAsync();
        var columns = await ActiveColumns(workspaceId).AsNoTracking()
            .Include(c => c.Board).OrderBy(c => c.Board.ProjectId).ThenBy(c => c.Order).ToListAsync();
        return new(task, projects, columns);
    }

    public async Task<bool> DeleteAsync(int id)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var actorUserId = await workspaceAccess.GetCurrentUserIdAsync();
        var task = await WorkspaceTasks(workspaceId)
            .Include(t => t.TaskAssignees)
            .Include(t => t.TaskLabels)
            .Include(t => t.Attachments)
            .FirstOrDefaultAsync(t => t.Id == id);
        if (task is null) return false;
        var boardId = await db.BoardColumns.Where(c => c.Id == task.BoardColumnId).Select(c => c.BoardId).FirstOrDefaultAsync();

        await activityLog.QueueAsync(
            workspaceId,
            ActivityEntityType.Task,
            task.Id,
            ActivityActionType.Deleted,
            $"Task '{task.Title}' was deleted.");

        var notificationsToSend = task.TaskAssignees
            .Select(a => a.UserId)
            .Where(userId => actorUserId is null || userId != actorUserId.Value)
            .Distinct()
            .Select(userId => notificationService.Create(
                userId,
                workspaceId,
                "Task deleted",
                $"Task '{task.Title}' was deleted.",
                "TaskDeleted",
                $"/Tasks?projectId={task.ProjectId}"))
            .ToList();

        // Record the task's files before deleting it, so they are removed only after the delete is saved
        // (and retried later by AttachmentCleanup if removing them fails now).
        var cleanup = attachmentStorage.Track(task.Attachments.Select(attachment => attachment.StorageKey));
        using (cleanup)
        {
            db.TaskLabels.RemoveRange(task.TaskLabels);
            db.Tasks.Remove(task);
            await db.SaveChangesAsync();
        }
        if (cleanup is not null) await attachmentStorage.ReconcileAsync(db, cleanup.MarkerPath);

        foreach (var notification in notificationsToSend)
            await notificationService.SendToUserAsync(notification);

        await PublishBoardTaskChangedAsync(boardId, task.Id);
        return true;
    }

    public async Task<(bool Success, string? Error)> MoveToProjectAsync(int id, int projectId, int columnId)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var actorUserId = await workspaceAccess.GetCurrentUserIdAsync();
        var activeTasks = ActiveTasks(workspaceId);
        var task = await activeTasks
            .Include(t => t.TaskAssignees)
            .Include(t => t.TaskLabels)
            .Include(t => t.customFieldValues)
            .FirstOrDefaultAsync(t => t.Id == id);
        if (task is null || !await ActiveColumns(workspaceId, projectId).AnyAsync(c => c.Id == columnId))
            return (false, null);

        var eligibleIds = EligibleUsers(workspaceId).Select(u => u.Id);
        if (await db.TaskAssignees.AnyAsync(a => a.TaskId == task.Id && !eligibleIds.Contains(a.UserId)))
            return (false, "Remove assignees who neither belong to nor own the destination workspace before moving this task.");
        await using var transaction = await db.Database.BeginTransactionAsync();
        var oldColumnId = task.BoardColumnId;
        task.ProjectId = projectId;
        task.BoardColumnId = columnId;
        task.Position = (await activeTasks.Where(t => t.BoardColumnId == columnId && t.Id != task.Id)
            .Select(t => (int?)t.Position).MaxAsync() ?? -1) + 1;
        db.TaskLabels.RemoveRange(task.TaskLabels);
        db.TaskCustomFieldValues.RemoveRange(task.customFieldValues);

        await activityLog.QueueAsync(
            workspaceId,
            ActivityEntityType.Task,
            task.Id,
            ActivityActionType.Moved,
            $"Task '{task.Title}' was moved to another project.");

        var notificationsToSend = task.TaskAssignees
            .Select(a => a.UserId)
            .Where(userId => actorUserId is null || userId != actorUserId.Value)
            .Distinct()
            .Select(userId => notificationService.Create(
                userId,
                workspaceId,
                "Task moved to another project",
                $"Task '{task.Title}' was moved to another project.",
                "TaskMovedToProject",
                $"/Task/Details/{task.Id}"))
            .ToList();

        await db.SaveChangesAsync();
        var oldColumnTasks = await ActiveTasksInColumnAsync(workspaceId, oldColumnId, task.Id);
        SetTaskPositions(oldColumnTasks);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        foreach (var notification in notificationsToSend)
            await notificationService.SendToUserAsync(notification);

        var oldBoardId = await db.BoardColumns.Where(c => c.Id == oldColumnId).Select(c => (int?)c.BoardId).FirstOrDefaultAsync();
        var newBoardId = await db.BoardColumns.Where(c => c.Id == columnId).Select(c => (int?)c.BoardId).FirstOrDefaultAsync();
        if (oldBoardId is int oldBid) await PublishBoardTaskChangedAsync(oldBid, task.Id);
        if (newBoardId is int newBid && newBid != oldBoardId) await PublishBoardTaskChangedAsync(newBid, task.Id);

        return (true, null);
    }

    public async Task<int?> CopyToProjectAsync(int id, int projectId, int columnId)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var actorUserId = await workspaceAccess.GetCurrentUserIdAsync();
        if (actorUserId is null) return null;

        var activeTasks = ActiveTasks(workspaceId);
        var source = await WithAssignmentsAndLabels(activeTasks.AsNoTracking(), workspaceId).Include(t => t.subtasks)
            .Include(t => t.customFieldValues.Where(v => v.CustomField.ProjectId == v.Task.ProjectId)).ThenInclude(v => v.CustomField)
            .FirstOrDefaultAsync(t => t.Id == id);
        if (source is null || !await ActiveColumns(workspaceId, projectId).AnyAsync(c => c.Id == columnId)) return null;

        var project = await ActiveProjects(workspaceId).SingleOrDefaultAsync(p => p.Id == projectId);
        if (project is null || !await EligibleUsers(workspaceId).AnyAsync(u => u.Id == project.CreatedByUserId)) return null;
        await using var transaction = await db.Database.BeginTransactionAsync();
        var copy = new AllTask
        {
            Title = source.Title,
            Description = source.Description,
            ProjectId = project.Id,
            BoardColumnId = columnId,
            CreatedByUserId = actorUserId.Value,
            Priority = source.Priority,
            DueDate = source.DueDate,
            EstimatedTime = source.EstimatedTime
        };
        copy.Position = (await activeTasks.Where(t => t.BoardColumnId == columnId)
            .Select(t => (int?)t.Position).MaxAsync() ?? -1) + 1;
        db.Tasks.Add(copy); await db.SaveChangesAsync();
        foreach (var subtask in source.subtasks) db.SubTasks.Add(new SubTask { TaskId = copy.Id, Title = subtask.Title, Position = subtask.Position, CreatedAt = DateTime.UtcNow });
        var labels = await db.Labels.Where(l => l.ProjectId == project.Id).ToListAsync();
        foreach (var label in source.TaskLabels.Select(l => labels.FirstOrDefault(x => x.Name == l.labels.Name)).Where(x => x is not null))
            db.TaskLabels.Add(new TaskLabel { TaskId = copy.Id, LabelId = label!.Id });
        foreach (var assignee in source.TaskAssignees)
            db.TaskAssignees.Add(new TaskAssignee { TaskId = copy.Id, UserId = assignee.UserId, AssignedAt = DateTime.UtcNow });
        var fields = await db.CustomFields.Where(f => f.ProjectId == project.Id).ToListAsync();
        foreach (var value in source.customFieldValues)
        { var field = fields.FirstOrDefault(f => f.Name == value.CustomField.Name); if (field is not null) db.TaskCustomFieldValues.Add(new TaskCustomFieldValue { TaskId = copy.Id, CustomFieldId = field.Id, Value = value.Value }); }

        await activityLog.QueueAsync(
            workspaceId,
            ActivityEntityType.Task,
            copy.Id,
            ActivityActionType.Created,
            $"Task '{copy.Title}' was copied to this project.");

        var notificationsToSend = source.TaskAssignees
            .Select(a => a.UserId)
            .Where(userId => userId != actorUserId.Value)
            .Distinct()
            .Select(userId => notificationService.Create(
                userId,
                workspaceId,
                "New task assignment",
                $"You have been assigned to task '{copy.Title}'.",
                "TaskAssigned",
                $"/Task/Details/{copy.Id}"))
            .ToList();
        var assignmentEmailsToSend = source.TaskAssignees
           .Where(a => a.UserId != actorUserId.Value &&
                a.User.EmailConfirmed &&
                !string.IsNullOrWhiteSpace(a.User.Email))
           .Select(a => new
           {
               Email = a.User.Email!,
               Subject = $"New task assignment: {copy.Title}",
               HtmlBody = $"""
                   <h2>New Task Assignment</h2>
                   <p>You have been assigned to task <strong>{System.Net.WebUtility.HtmlEncode(copy.Title)}</strong>.</p>
                   """
           })
           .ToList();

        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        foreach (var notification in notificationsToSend)
            await notificationService.SendToUserAsync(notification);

        foreach (var email in assignmentEmailsToSend)
        {
            try
            {
                await emailSender.SendAsync(email.Email, email.Subject, email.HtmlBody);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to send assignment email for copied task {TaskId}.", copy.Id);
            }
        }

        return copy.Id;
    }

    public async Task<TaskOperationResult> SetCustomFieldAsync(int taskId, int fieldId, string? value)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var task = await ActiveTasks(workspaceId).FirstOrDefaultAsync(t => t.Id == taskId);

        var field = task is null
            ? null
            : await db.CustomFields.FirstOrDefaultAsync(
                f => f.Id == fieldId && f.ProjectId == task.ProjectId);

        if (field is null)
            return TaskOperationResult.NotFound;

        var normalized = value?.Trim();

        if (field.IsRequired && string.IsNullOrWhiteSpace(normalized))
            return TaskOperationResult.Invalid;

        if (string.IsNullOrEmpty(normalized))
            normalized = null;

        if (normalized?.Length > 4000 ||
            !IsValidCustomFieldValue(field.DataType, normalized))
        {
            return TaskOperationResult.Invalid;
        }

        var item = await db.TaskCustomFieldValues
            .FirstOrDefaultAsync(v => v.TaskId == taskId && v.CustomFieldId == fieldId);

        var oldValue = item?.Value;

        if (item is null)
        {
            db.TaskCustomFieldValues.Add(new TaskCustomFieldValue
            {
                TaskId = taskId,
                CustomFieldId = fieldId,
                Value = normalized
            });
        }
        else
        {
            item.Value = normalized;
        }

        if (!string.Equals(oldValue, normalized, StringComparison.Ordinal))
        {
            await activityLog.QueueAsync(
                workspaceId,
                ActivityEntityType.Task,
                taskId,
                ActivityActionType.Updated,
                $"Custom field '{field.Name}' was updated on a task.");
        }

        await db.SaveChangesAsync();
        return TaskOperationResult.Success;
    }

    public async Task<bool> AddSubtaskAsync(int taskId, string title)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        if (!await ActiveTasks(workspaceId).AnyAsync(t => t.Id == taskId) ||
            string.IsNullOrWhiteSpace(title) ||
            title.Trim().Length > 200)
        {
            return false;
        }

        var position = await db.SubTasks
            .Where(s => s.TaskId == taskId)
            .Select(s => (int?)s.Position)
            .MaxAsync() ?? -1;

        var subtask = new SubTask
        {
            TaskId = taskId,
            Title = title.Trim(),
            Position = position + 1,
            CreatedAt = DateTime.UtcNow
        };

        db.SubTasks.Add(subtask);
        await db.SaveChangesAsync();

        await activityLog.QueueAsync(
            workspaceId,
            ActivityEntityType.Subtask,
            subtask.Id,
            ActivityActionType.Created,
            $"Subtask '{subtask.Title}' was added to task #{taskId}.");

        await db.SaveChangesAsync();
        return true;
    }

    public async Task<bool> UpdateSubtaskAsync(int taskId, int subtaskId, string title)
    {
        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > 200)
        {
            return false;
        }

        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var subtasks = await QueryActiveSubtasksAsync();
        var subtask = await subtasks.FirstOrDefaultAsync(
            s => s.Id == subtaskId && s.TaskId == taskId);

        if (subtask is null)
        {
            return false;
        }

        var updatedTitle = title.Trim();
        if (subtask.Title == updatedTitle)
        {
            return true;
        }

        subtask.Title = updatedTitle;

        await activityLog.QueueAsync(
            workspaceId,
            ActivityEntityType.Subtask,
            subtask.Id,
            ActivityActionType.Updated,
            $"Subtask '{subtask.Title}' was updated in task #{taskId}.");

        await db.SaveChangesAsync();
        return true;
    }

    public async Task<bool> DeleteSubtaskAsync(int taskId, int subtaskId)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var subtasks = await QueryActiveSubtasksAsync();
        var subtask = await subtasks.FirstOrDefaultAsync(
            s => s.Id == subtaskId && s.TaskId == taskId);

        if (subtask is null)
        {
            return false;
        }

        var removedPosition = subtask.Position;
        var removedTitle = subtask.Title;

        db.SubTasks.Remove(subtask);

        var remaining = await subtasks
            .Where(s => s.TaskId == taskId && s.Position > removedPosition)
            .OrderBy(s => s.Position)
            .ToListAsync();

        foreach (var item in remaining)
        {
            item.Position--;
        }

        await activityLog.QueueAsync(
            workspaceId,
            ActivityEntityType.Subtask,
            subtaskId,
            ActivityActionType.Deleted,
            $"Subtask '{removedTitle}' was deleted from task #{taskId}.");

        await db.SaveChangesAsync();
        return true;
    }

    public async Task<bool> ReorderSubtaskAsync(
        int taskId,
        int subtaskId,
        int destinationPosition)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var activeSubtasks = await QueryActiveSubtasksAsync();

        await using var transaction =
            await db.Database.BeginTransactionAsync(
                System.Data.IsolationLevel.Serializable);

        var subtasks = await activeSubtasks
            .Where(s => s.TaskId == taskId)
            .OrderBy(s => s.Position)
            .ThenBy(s => s.Id)
            .ToListAsync();

        var subtask = subtasks.FirstOrDefault(s => s.Id == subtaskId);
        if (subtask is null)
        {
            return false;
        }

        var oldPosition = subtask.Position;

        subtasks.Remove(subtask);
        subtasks.Insert(
            Math.Clamp(destinationPosition, 0, subtasks.Count),
            subtask);

        for (var index = 0; index < subtasks.Count; index++)
        {
            subtasks[index].Position = index;
        }

        if (subtask.Position != oldPosition)
        {
            await activityLog.QueueAsync(
                workspaceId,
                ActivityEntityType.Subtask,
                subtask.Id,
                ActivityActionType.Moved,
                $"Subtask '{subtask.Title}' was reordered in task #{taskId}.");
        }

        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return true;
    }

    public async Task<int?> ToggleSubtaskAsync(int id, int taskId)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var subtasks = await QueryActiveSubtasksAsync();
        var item = await subtasks.FirstOrDefaultAsync(
            s => s.Id == id && s.TaskId == taskId);

        if (item is null)
        {
            return null;
        }

        item.IsCompleted = !item.IsCompleted;

        await activityLog.QueueAsync(
            workspaceId,
            ActivityEntityType.Subtask,
            item.Id,
            ActivityActionType.Updated,
            $"Subtask '{item.Title}' was marked {(item.IsCompleted ? "complete" : "incomplete")} in task #{taskId}.");

        await db.SaveChangesAsync();

        if (item.IsCompleted)
            await TryAutoMoveTaskWhenSubtasksCompleteAsync(taskId, workspaceId);

        return item.TaskId;
    }

    private async Task TryAutoMoveTaskWhenSubtasksCompleteAsync(int taskId, int? workspaceId)
    {
        var task = await ActiveTasks(workspaceId)
            .Include(t => t.subtasks)
            .Include(t => t.BoardColumn).ThenInclude(c => c.Board)
            .FirstOrDefaultAsync(t => t.Id == taskId);

        if (task is null || task.subtasks.Count == 0 || task.subtasks.Any(s => !s.IsCompleted))
            return;

        var doneColumn = await db.BoardColumns
            .Where(c => c.BoardId == task.BoardColumn.BoardId
                && !c.IsArchived
                && c.Status == TaskFlow_Project_Managment_System.Models.Enums.TaskStatus.Taskstatus.Done
                && c.Id != task.BoardColumnId)
            .OrderBy(c => c.Order)
            .FirstOrDefaultAsync();

        if (doneColumn is null)
            return;

        var sourceColumnId = task.BoardColumnId;
        var destinationTasks = await ActiveTasks(workspaceId)
            .Where(t => t.BoardColumnId == doneColumn.Id && t.Id != task.Id)
            .OrderBy(t => t.Position).ThenBy(t => t.Id)
            .ToListAsync();

        task.BoardColumnId = doneColumn.Id;
        destinationTasks.Add(task);
        SetTaskPositions(destinationTasks);

        var sourceTasks = await ActiveTasksInColumnAsync(workspaceId, sourceColumnId, task.Id);
        SetTaskPositions(sourceTasks);

        await activityLog.QueueAsync(workspaceId, ActivityEntityType.Task, task.Id, ActivityActionType.Moved,
            $"Task '{task.Title}' was auto-moved to '{doneColumn.Title}' because all subtasks were completed.");

        await db.SaveChangesAsync();
        await PublishBoardTaskChangedAsync(task.BoardColumn.BoardId, task.Id);
    }

    private async Task<IQueryable<SubTask>> QueryActiveSubtasksAsync()
    {
        var tasks = ActiveTasks(await workspaceAccess.GetSelectedWorkspaceIdAsync());
        return db.SubTasks.Where(subtask => tasks.Any(task => task.Id == subtask.TaskId));
    }

    public async Task<(bool Found, string? Error)> UploadAttachmentAsync(int taskId, IFormFile? file)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var uploadedByUserId = await workspaceAccess.GetCurrentUserIdAsync();
        if (uploadedByUserId is null || !await ActiveTasks(workspaceId).AnyAsync(t => t.Id == taskId))
            return (false, null);

        if (file is null || file.Length <= 0) return (true, "Choose a file with content.");
        // The size limit is set in the Admin Panel (System settings); storage is limited by the workspace's plan.
        var maxFileSize = await systemSettings.GetMaxAttachmentBytesAsync();
        if (file.Length > maxFileSize)
            return (true, $"Choose a file no larger than {maxFileSize / 1_048_576d:0.##} MB.");
        if (workspaceId is int storageWorkspaceId &&
            await subscriptions.CheckStorageAsync(storageWorkspaceId, file.Length) is { } storageError)
            return (true, storageError);

        var originalName = Path.GetFileName(file.FileName.Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(originalName) || originalName.Length > 255 || originalName.Any(char.IsControl))
            return (true, "Choose a file with a valid filename.");
        var extension = Path.GetExtension(originalName).ToLowerInvariant();
        if (!attachmentStorage.AllowedExtensions.Contains(extension))
            return (true, "This file type is not supported.");

        PendingAttachmentCleanup? cleanup = null;
        try
        {
            if (!await AttachmentContent.MatchesAsync(file, extension))
                return (true, "The file content does not match its extension.");

            var storedName = $"{Guid.NewGuid():N}{extension}";
            cleanup = attachmentStorage.Track([storedName])!;
            using (cleanup)
            {
                var path = attachmentStorage.Resolve(storedName);
                await using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    await file.CopyToAsync(stream);
                    if (stream.Length != file.Length) throw new IOException("Attachment upload was incomplete.");
                }

                var attachment = new Attachment
                {
                    TaskId = taskId, UploadedByUserId = uploadedByUserId.Value, FileName = originalName,
                    StoredFileName = storedName, StorageKey = storedName, ContentType = AttachmentContent.ContentType(extension),
                    FileSize = file.Length, UploadedAt = DateTime.UtcNow
                };
                db.Attachments.Add(attachment);
                await db.SaveChangesAsync();

                await activityLog.QueueAsync(
                    workspaceId,
                    ActivityEntityType.Attachment,
                    attachment.Id,
                    ActivityActionType.Uploaded,
                    $"Attachment '{originalName}' was uploaded to task #{taskId}.");
                await db.SaveChangesAsync();
            }
            attachmentStorage.Forget(cleanup.MarkerPath);
            return (true, null);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException
            or ArgumentException or DbUpdateException or System.Data.Common.DbException)
        {
            logger.LogError(exception, "Unable to save an attachment for task {TaskId}.", taskId);
            if (cleanup is not null) await attachmentStorage.ReconcileAsync(db, cleanup.MarkerPath);
            return (true, "The file could not be saved. Try uploading it again.");
        }
    }

    public async Task<(bool Found, Stream? Content, string ContentType, string FileName)> DownloadAttachmentAsync(
        int taskId, int attachmentId, bool includeArchived = true)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var attachments = AttachmentsForTasks(includeArchived ? WorkspaceTasks(workspaceId) : ActiveTasks(workspaceId));
        var attachment = await attachments.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == attachmentId && a.TaskId == taskId);
        if (attachment is null) return (false, null, string.Empty, string.Empty);

        FileStream content;
        string filename;
        try
        {
            filename = Path.GetFileName(attachment.FileName.Replace('\\', '/'));
            if (string.IsNullOrWhiteSpace(filename) || filename.Any(char.IsControl)) filename = "attachment";
            content = new FileStream(attachmentStorage.Resolve(attachment.StorageKey), FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            logger.LogWarning(exception, "Attachment {AttachmentId} for task {TaskId} is unavailable.", attachmentId, taskId);
            return (true, null, string.Empty, string.Empty);
        }

        await activityLog.QueueAsync(
            workspaceId,
            ActivityEntityType.Attachment,
            attachment.Id,
            ActivityActionType.Downloaded,
            $"Attachment '{attachment.FileName}' was downloaded from task #{taskId}.");
        await db.SaveChangesAsync();

        return (true, content, AttachmentContent.ContentType(Path.GetExtension(filename).ToLowerInvariant()), filename);
    }

    public async Task<(bool Found, string? Error, bool Deleted)> DeleteAttachmentAsync(int taskId, int attachmentId)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var actor = await workspaceAccess.GetCurrentUserIdAsync();
        var access = workspaceId is int id ? await workspaceAccess.GetAccessAsync(id) : null;
        if (actor is null || access is null) return (false, null, false);

        var attachments = AttachmentsForTasks(ActiveTasks(workspaceId));
        var attachment = await attachments.FirstOrDefaultAsync(a => a.Id == attachmentId && a.TaskId == taskId);
        // Only the uploader or a workspace owner/admin may remove an attachment.
        if (attachment is null || (attachment.UploadedByUserId != actor && !access.IsOwnerOrAdmin))
            return (false, null, false);

        try
        {
            var cleanup = attachmentStorage.Track([attachment.StorageKey])!;
            using (cleanup)
            {
                await activityLog.QueueAsync(
                    workspaceId,
                    ActivityEntityType.Attachment,
                    attachment.Id,
                    ActivityActionType.Removed,
                    $"Attachment '{attachment.FileName}' was removed from task #{taskId}.");

                db.Attachments.Remove(attachment);
                await db.SaveChangesAsync();
            }
            var completed = await attachmentStorage.ReconcileAsync(db, cleanup.MarkerPath);
            return (true, completed ? null : "The attachment was removed from the task. File cleanup is pending.", true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException
            or ArgumentException or DbUpdateException or System.Data.Common.DbException)
        {
            logger.LogError(exception, "Could not remove attachment {AttachmentId} for task {TaskId}.", attachmentId, taskId);
            return (true, "The attachment could not be removed. Try again.", false);
        }
    }

    private IQueryable<Attachment> AttachmentsForTasks(IQueryable<AllTask> tasks) =>
        db.Attachments.Where(attachment => tasks.Any(task => task.Id == attachment.TaskId));

    public async Task<TaskOperationResult> AddCommentAsync(int taskId, string content)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var userId = await workspaceAccess.GetCurrentUserIdAsync();

        if (userId is null ||
            !await ActiveTasks(workspaceId).AnyAsync(t => t.Id == taskId))
            return TaskOperationResult.NotFound;

        if (string.IsNullOrWhiteSpace(content) || content.Trim().Length > 4000)
            return TaskOperationResult.Invalid;

        await using var transaction = await db.Database.BeginTransactionAsync();

        var comment = new Comments
        {
            TaskId = taskId,
            UserId = userId.Value,
            Content = content.Trim(),
            CreatedAt = DateTime.UtcNow
        };

        db.Comments.Add(comment);
        await db.SaveChangesAsync();

        await activityLog.QueueAsync(
            workspaceId,
            ActivityEntityType.Comment,
            comment.Id,
            ActivityActionType.Added,
            $"A comment was added to task #{taskId}.");

        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return TaskOperationResult.Success;
    }

    public async Task<TaskListData?> GetListAsync(string? search, int? projectId, int? assigneeId, int? priority, int? status, int? labelId, DateTime? dueBefore, bool archived = false)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        if (workspaceId is null) return null;

        var projects = ActiveProjects(workspaceId).AsNoTracking();
        var users = EligibleUsers(workspaceId).AsNoTracking();
        var labels = db.Labels.AsNoTracking().Where(l => l.Project.WorkspaceId == workspaceId && !l.Project.IsArchived);
        if ((projectId is int project && !await projects.AnyAsync(p => p.Id == project)) ||
            (assigneeId is int assignee && !await users.AnyAsync(u => u.Id == assignee)) ||
            (labelId is int label && !await labels.AnyAsync(l => l.Id == label))) return null;

        var tasks = archived ? WorkspaceTasks(workspaceId).Where(t => t.IsArchived) : ActiveTasks(workspaceId);
        IQueryable<AllTask> query = WithAssignmentsAndLabels(tasks.AsNoTracking(), workspaceId)
            .Include(t => t.projects).Include(t => t.BoardColumn);
        if (!string.IsNullOrWhiteSpace(search)) query = query.Where(t => t.Title.Contains(search));
        if (projectId.HasValue) query = query.Where(t => t.ProjectId == projectId);
        if (assigneeId.HasValue) query = query.Where(t => t.TaskAssignees.Any(a => a.UserId == assigneeId));
        if (priority.HasValue) query = query.Where(t => (int)t.Priority == priority);
        if (status.HasValue) query = query.Where(t => (int)t.BoardColumn.Status == status);
        if (labelId.HasValue) query = query.Where(t => t.TaskLabels.Any(l => l.LabelId == labelId && l.labels.ProjectId == t.ProjectId));
        if (dueBefore.HasValue) query = query.Where(t => t.DueDate != null && t.DueDate <= dueBefore);
        return new TaskListData(await query.OrderBy(t => t.DueDate).ThenBy(t => t.Title).ToListAsync(),
            await projects.OrderBy(p => p.Name).ToListAsync(),
            await users.OrderBy(u => u.FullName).ToListAsync(),
            await labels.OrderBy(l => l.Name).ToListAsync());
    }

    public async Task<bool> ArchiveAsync(int taskId, int projectId)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var actorUserId = await workspaceAccess.GetCurrentUserIdAsync();
        if (actorUserId is null) return false;
        var task = await ActiveTasks(workspaceId)
            .Include(t => t.TaskAssignees)
            .Include(t => t.BoardColumn)
            .FirstOrDefaultAsync(t => t.Id == taskId && t.ProjectId == projectId);
        if (task is null) return false;
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var columnId = task.BoardColumnId;
        task.IsArchived = true;
        task.ArchivedAt = DateTime.UtcNow;
        task.ArchivedByUserId = actorUserId;

        await activityLog.QueueAsync(
            workspaceId,
            ActivityEntityType.Task,
            task.Id,
            ActivityActionType.Archived,
            $"Task '{task.Title}' was archived.");

        var notificationsToSend = task.TaskAssignees
            .Select(a => a.UserId)
            .Where(userId => userId != actorUserId.Value)
            .Distinct()
            .Select(userId => notificationService.Create(
                userId,
                workspaceId,
                "Task archived",
                $"Task '{task.Title}' was archived.",
                "TaskArchived",
                $"/Task/Details/{task.Id}"))
            .ToList();

        await db.SaveChangesAsync();
        SetTaskPositions(await ActiveTasksInColumnAsync(workspaceId, columnId, task.Id));
        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        foreach (var notification in notificationsToSend)
            await notificationService.SendToUserAsync(notification);

        await PublishBoardTaskChangedAsync(task.BoardColumn.BoardId, task.Id);
        return true;
    }

    public async Task<TaskOperationResult> RestoreAsync(int taskId, int projectId)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var actorUserId = await workspaceAccess.GetCurrentUserIdAsync();
        var task = await WorkspaceTasks(workspaceId)
            .Include(t => t.projects)
            .Include(t => t.BoardColumn).ThenInclude(c => c.Board)
            .Include(t => t.TaskAssignees)
            .FirstOrDefaultAsync(t => t.Id == taskId && t.ProjectId == projectId);
        if (task is null) return TaskOperationResult.NotFound;
        if (!task.IsArchived || task.projects.IsArchived || task.BoardColumn.IsArchived || task.BoardColumn.Board.IsArchived)
            return TaskOperationResult.Invalid;
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var columnTasks = await ActiveTasksInColumnAsync(workspaceId, task.BoardColumnId, task.Id);
        var insertAt = Math.Clamp(task.Position, 0, columnTasks.Count);
        task.IsArchived = false;
        task.ArchivedAt = null;
        task.ArchivedByUserId = null;
        columnTasks.Insert(insertAt, task);
        SetTaskPositions(columnTasks);

        await activityLog.QueueAsync(
            workspaceId,
            ActivityEntityType.Task,
            task.Id,
            ActivityActionType.Restored,
            $"Task '{task.Title}' was restored.");

        var notificationsToSend = task.TaskAssignees
            .Select(a => a.UserId)
            .Where(userId => actorUserId is null || userId != actorUserId.Value)
            .Distinct()
            .Select(userId => notificationService.Create(
                userId,
                workspaceId,
                "Task restored",
                $"Task '{task.Title}' was restored.",
                "TaskRestored",
                $"/Task/Details/{task.Id}"))
            .ToList();

        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        foreach (var notification in notificationsToSend)
            await notificationService.SendToUserAsync(notification);

        await PublishBoardTaskChangedAsync(task.BoardColumn.BoardId, task.Id);
        return TaskOperationResult.Success;
    }

    private async Task<List<AllTask>> ActiveTasksInColumnAsync(int? workspaceId, int columnId, int excludeTaskId) => await ActiveTasks(workspaceId)
        .Where(task => task.BoardColumnId == columnId && task.Id != excludeTaskId)
        .OrderBy(task => task.Position).ThenBy(task => task.Id).ToListAsync();

    private static void SetTaskPositions(IReadOnlyList<AllTask> tasks)
    { for (var index = 0; index < tasks.Count; index++) tasks[index].Position = index; }

    private async Task PublishBoardTaskChangedAsync(int boardId, int taskId)
    {
        try
        {
            await hub.Clients.Group(NotificationHub.BoardGroup(boardId))
                .SendAsync("BoardTaskChanged", new { boardId, taskId });
        }
        catch
        {
        }
    }

    private static string BuildTaskConcurrencyToken(AllTask task)
    {
        var assignees = string.Join(",", task.TaskAssignees.Select(a => a.UserId).OrderBy(x => x));
        var labels = string.Join(",", task.TaskLabels.Select(l => l.LabelId).OrderBy(x => x));
        var raw = string.Join("|",
            task.Title ?? "",
            task.Description ?? "",
            ((int)task.Priority).ToString(),
            task.BoardColumnId.ToString(),
            task.DueDate?.ToString("O") ?? "",
            task.EstimatedTime?.ToString(CultureInfo.InvariantCulture) ?? "",
            assignees,
            labels);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(raw)));
    }

    internal IQueryable<AllTask> ActiveTasks(int? workspaceId) => WorkspaceTasks(workspaceId).Where(task =>
        !task.IsArchived && !task.projects.IsArchived && !task.BoardColumn.IsArchived && !task.BoardColumn.Board.IsArchived);

    private static IQueryable<AllTask> WithAssignmentsAndLabels(IQueryable<AllTask> tasks, int? workspaceId) =>
        tasks.Include(t => t.TaskAssignees.Where(a => a.User.WorkspaceId == workspaceId ||
                a.User.OwnedWorkspaces.Any(w => w.Id == workspaceId))).ThenInclude(a => a.User)
            .Include(t => t.TaskLabels.Where(l => l.labels.ProjectId == l.tasks.ProjectId)).ThenInclude(l => l.labels);

    private static bool IsValidCustomFieldValue(CustomFieldType type, string? value)
    {
        if (value is null) return true;
        return type switch
        {
            CustomFieldType.Text => true,
            CustomFieldType.Number => decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out _),
            CustomFieldType.Date => DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
            CustomFieldType.Checkbox => bool.TryParse(value, out _),
            // CustomField has no configured option list, so membership cannot be checked.
            CustomFieldType.Dropdown => !string.IsNullOrWhiteSpace(value),
            _ => false
        };
    }
}

public enum TaskOperationResult { Success, NotFound, Invalid }

public sealed record TaskListData(IReadOnlyList<AllTask> Tasks, IReadOnlyList<Models.Project> Projects,
    IReadOnlyList<Models.User> Users, IReadOnlyList<Label> Labels);
public sealed record TaskDetailsData(AllTask? Task, IReadOnlyList<Models.Project> Projects,
    IReadOnlyList<BoardColumn> DestinationColumns);