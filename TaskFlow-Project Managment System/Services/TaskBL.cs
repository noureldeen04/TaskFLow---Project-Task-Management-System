using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Context;
using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Models.ViewModels;
using TaskFlow_Project_Managment_System.Models.Enums;
using System.Globalization;
using Microsoft.AspNetCore.Http;

namespace TaskFlow_Project_Managment_System.Services;

public sealed class TaskBL(WorkFlowContext db, WorkspaceAccessService workspaceAccess,
    AttachmentStorage attachmentStorage, ILogger<TaskBL> logger)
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
            Id = task.Id, Title = task.Title, Description = task.Description, ProjectId = task.ProjectId,
            BoardColumnId = task.BoardColumnId, Priority = (int)task.Priority, DueDate = task.DueDate,
            EstimatedTime = task.EstimatedTime,
            AssigneeIds = task.TaskAssignees.Select(a => a.UserId).ToList(),
            LabelIds = task.TaskLabels.Select(l => l.LabelId).ToList()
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
        var assigneeIds = isEdit ? model.AssigneeIds.Distinct().ToList() : new List<int>();
        var eligibleUsers = EligibleUsers(workspaceId);
        if (!isEdit && model.AssigneeIds.Count > 0) errors.Add("Assign users after creating the task.");
        if (assigneeIds.Count > 0 && await eligibleUsers.CountAsync(u => assigneeIds.Contains(u.Id)) != assigneeIds.Count)
            errors.Add("Assignees must belong to or own the project workspace.");
        if (!isEdit && !await eligibleUsers.AnyAsync(u => u.Id == project.CreatedByUserId))
            errors.Add("This project has no valid workspace creator.");
        if (await db.Labels.CountAsync(l => model.LabelIds.Contains(l.Id) && l.ProjectId == projectId) != model.LabelIds.Distinct().Count())
            errors.Add("Choose labels belonging to this project.");
        if (errors.Count > 0) return errors;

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
        foreach (var labelId in model.LabelIds.Distinct()) db.TaskLabels.Add(new TaskLabel { TaskId = task.Id, LabelId = labelId });
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        model.Id = task.Id;
        return errors;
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
        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable)
            : null;
        var task = await WorkspaceTasks(workspaceId).Include(t => t.TaskLabels).Include(t => t.Attachments)
            .FirstOrDefaultAsync(t => t.Id == id);
        if (task is null) return false;
        var cleanup = attachmentStorage.Track(task.Attachments.Select(attachment => attachment.StorageKey));
        using (cleanup)
        {
            db.TaskLabels.RemoveRange(task.TaskLabels);
            db.Tasks.Remove(task);
            await db.SaveChangesAsync();
            if (transaction is not null) await transaction.CommitAsync();
        }
        if (cleanup is not null) await attachmentStorage.ReconcileAsync(db, cleanup.MarkerPath);
        return true;
    }

    public async Task<(bool Success, string? Error)> MoveToProjectAsync(int id, int projectId, int columnId)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var activeTasks = ActiveTasks(workspaceId);
        var task = await activeTasks.Include(t => t.TaskLabels).Include(t => t.customFieldValues).FirstOrDefaultAsync(t => t.Id == id);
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
        db.TaskLabels.RemoveRange(task.TaskLabels); db.TaskCustomFieldValues.RemoveRange(task.customFieldValues);
        await db.SaveChangesAsync();
        var oldColumnTasks = await ActiveTasksInColumnAsync(workspaceId, oldColumnId, task.Id);
        SetTaskPositions(oldColumnTasks);
        await db.SaveChangesAsync(); await transaction.CommitAsync(); return (true, null);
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
        var copy = new AllTask { Title = source.Title, Description = source.Description, ProjectId = project.Id,
            BoardColumnId = columnId, CreatedByUserId = actorUserId.Value, Priority = source.Priority,
            DueDate = source.DueDate, EstimatedTime = source.EstimatedTime };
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
        await db.SaveChangesAsync(); await transaction.CommitAsync(); return copy.Id;
    }

    public async Task<TaskOperationResult> SetCustomFieldAsync(int taskId, int fieldId, string? value)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var task = await ActiveTasks(workspaceId).FirstOrDefaultAsync(t => t.Id == taskId);
        var field = task is null ? null : await db.CustomFields.FirstOrDefaultAsync(f => f.Id == fieldId && f.ProjectId == task.ProjectId);
        if (field is null) return TaskOperationResult.NotFound;
        var normalized = value?.Trim();
        if (field.IsRequired && string.IsNullOrWhiteSpace(normalized)) return TaskOperationResult.Invalid;
        if (string.IsNullOrEmpty(normalized)) normalized = null;
        if (normalized?.Length > 4000 || !IsValidCustomFieldValue(field.DataType, normalized)) return TaskOperationResult.Invalid;
        var item = await db.TaskCustomFieldValues.FirstOrDefaultAsync(v => v.TaskId == taskId && v.CustomFieldId == fieldId);
        if (item is null) db.TaskCustomFieldValues.Add(new TaskCustomFieldValue { TaskId = taskId, CustomFieldId = fieldId, Value = normalized }); else item.Value = normalized;
        await db.SaveChangesAsync(); return TaskOperationResult.Success;
    }

    public async Task<bool> AddSubtaskAsync(int taskId, string title)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        if (!await ActiveTasks(workspaceId).AnyAsync(t => t.Id == taskId) ||
            string.IsNullOrWhiteSpace(title) || title.Trim().Length > 200) return false;
        var position = await db.SubTasks.Where(s => s.TaskId == taskId).Select(s => (int?)s.Position).MaxAsync() ?? -1;
        db.SubTasks.Add(new SubTask { TaskId = taskId, Title = title.Trim(), Position = position + 1, CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync(); return true;
    }

    public async Task<bool> UpdateSubtaskAsync(int taskId, int subtaskId, string title)
    {
        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > 200) return false;
        var subtasks = await QueryActiveSubtasksAsync();
        var subtask = await subtasks.FirstOrDefaultAsync(s => s.Id == subtaskId && s.TaskId == taskId);
        if (subtask is null) return false;
        subtask.Title = title.Trim();
        await db.SaveChangesAsync();
        return true;
    }

    public async Task<bool> DeleteSubtaskAsync(int taskId, int subtaskId)
    {
        var subtasks = await QueryActiveSubtasksAsync();
        var subtask = await subtasks.FirstOrDefaultAsync(s => s.Id == subtaskId && s.TaskId == taskId);
        if (subtask is null) return false;
        var removedPosition = subtask.Position;
        db.SubTasks.Remove(subtask);
        var remaining = await subtasks.Where(s => s.TaskId == taskId && s.Position > removedPosition)
            .OrderBy(s => s.Position).ToListAsync();
        foreach (var item in remaining) item.Position--;
        await db.SaveChangesAsync();
        return true;
    }

    public async Task<bool> ReorderSubtaskAsync(int taskId, int subtaskId, int destinationPosition)
    {
        var activeSubtasks = await QueryActiveSubtasksAsync();
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var subtasks = await activeSubtasks.Where(s => s.TaskId == taskId).OrderBy(s => s.Position).ThenBy(s => s.Id).ToListAsync();
        var subtask = subtasks.FirstOrDefault(s => s.Id == subtaskId);
        if (subtask is null) return false;
        subtasks.Remove(subtask);
        subtasks.Insert(Math.Clamp(destinationPosition, 0, subtasks.Count), subtask);
        for (var index = 0; index < subtasks.Count; index++) subtasks[index].Position = index;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return true;
    }

    public async Task<int?> ToggleSubtaskAsync(int id, int taskId)
    {
        var subtasks = await QueryActiveSubtasksAsync();
        var item = await subtasks.FirstOrDefaultAsync(s => s.Id == id && s.TaskId == taskId);
        if (item is null) return null;
        item.IsCompleted = !item.IsCompleted;
        await db.SaveChangesAsync();
        return item.TaskId;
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
        if (file.Length > attachmentStorage.MaxFileSize)
            return (true, $"Choose a file no larger than {attachmentStorage.MaxFileSize / 1_048_576d:0.##} MB.");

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
                db.Attachments.Add(new Attachment
                {
                    TaskId = taskId, UploadedByUserId = uploadedByUserId.Value, FileName = originalName,
                    StoredFileName = storedName, StorageKey = storedName, ContentType = AttachmentContent.ContentType(extension),
                    FileSize = file.Length, UploadedAt = DateTime.UtcNow
                });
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

    public async Task<(bool Found, Stream? Content, string ContentType, string FileName)> DownloadAttachmentAsync(int taskId, int attachmentId)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var attachments = AttachmentsForTasks(WorkspaceTasks(workspaceId));
        var attachment = await attachments.AsNoTracking().FirstOrDefaultAsync(a => a.Id == attachmentId && a.TaskId == taskId);
        if (attachment is null) return (false, null, string.Empty, string.Empty);

        try
        {
            var filename = Path.GetFileName(attachment.FileName.Replace('\\', '/'));
            if (string.IsNullOrWhiteSpace(filename) || filename.Any(char.IsControl)) filename = "attachment";
            var content = new FileStream(attachmentStorage.Resolve(attachment.StorageKey), FileMode.Open, FileAccess.Read, FileShare.Read);
            return (true, content, AttachmentContent.ContentType(Path.GetExtension(filename).ToLowerInvariant()), filename);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            logger.LogWarning(exception, "Attachment {AttachmentId} for task {TaskId} is unavailable.", attachmentId, taskId);
            return (true, null, string.Empty, string.Empty);
        }
    }

    public async Task<(bool Found, bool Deleted, string? Error)> DeleteAttachmentAsync(int taskId, int attachmentId)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var actor = await workspaceAccess.GetCurrentUserIdAsync();
        var access = workspaceId is int id ? await workspaceAccess.GetAccessAsync(id) : null;
        if (actor is null || access is null) return (false, false, null);

        var attachments = AttachmentsForTasks(ActiveTasks(workspaceId));
        var attachment = await attachments.FirstOrDefaultAsync(a => a.Id == attachmentId && a.TaskId == taskId);
        if (attachment is null || (attachment.UploadedByUserId != actor && !access.IsOwnerOrAdmin)) return (false, false, null);
        try
        {
            var cleanup = attachmentStorage.Track([attachment.StorageKey])!;
            using (cleanup)
            {
                db.Attachments.Remove(attachment);
                await db.SaveChangesAsync();
            }
            var completed = await attachmentStorage.ReconcileAsync(db, cleanup.MarkerPath);
            return (true, true, completed ? null : "The attachment was removed from the task. File cleanup is pending.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException
            or ArgumentException or DbUpdateException or System.Data.Common.DbException)
        {
            logger.LogError(exception, "Could not remove attachment {AttachmentId} for task {TaskId}.", attachmentId, taskId);
            return (true, false, "The attachment could not be removed. Try again.");
        }
    }

    private IQueryable<Attachment> AttachmentsForTasks(IQueryable<AllTask> tasks) =>
        db.Attachments.Where(attachment => tasks.Any(task => task.Id == attachment.TaskId));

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
        var task = await ActiveTasks(workspaceId).FirstOrDefaultAsync(t => t.Id == taskId && t.ProjectId == projectId);
        if (task is null) return false;
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var columnId = task.BoardColumnId;
        task.IsArchived = true;
        task.ArchivedAt = DateTime.UtcNow;
        task.ArchivedByUserId = actorUserId;
        await db.SaveChangesAsync();
        SetTaskPositions(await ActiveTasksInColumnAsync(workspaceId, columnId, task.Id));
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return true;
    }

    public async Task<TaskOperationResult> RestoreAsync(int taskId, int projectId)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var task = await WorkspaceTasks(workspaceId).Include(t => t.projects).Include(t => t.BoardColumn).ThenInclude(c => c.Board)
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
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return TaskOperationResult.Success;
    }

    private async Task<List<AllTask>> ActiveTasksInColumnAsync(int? workspaceId, int columnId, int excludeTaskId) => await ActiveTasks(workspaceId)
        .Where(task => task.BoardColumnId == columnId && task.Id != excludeTaskId)
        .OrderBy(task => task.Position).ThenBy(task => task.Id).ToListAsync();

    private static void SetTaskPositions(IReadOnlyList<AllTask> tasks)
    { for (var index = 0; index < tasks.Count; index++) tasks[index].Position = index; }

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
