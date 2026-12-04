using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Context;
using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Models.ViewModels;
using TaskFlow_Project_Managment_System.Models.Enums;
using System.Globalization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace TaskFlow_Project_Managment_System.Services;

public sealed class TaskBL(WorkFlowContext db, IWebHostEnvironment environment, IConfiguration configuration)
{

    public async Task PopulateChoicesAsync(TaskFormViewModel model)
    {
        model.Projects = await db.Projects.AsNoTracking().Where(p => !p.IsArchived).OrderBy(p => p.Name)
            .Select(p => new SelectListItem(p.Name, p.Id.ToString())).ToListAsync();
        model.Columns = await db.BoardColumns.AsNoTracking()
            .Where(c => c.Board.ProjectId == model.ProjectId && !c.IsArchived && !c.Board.IsArchived)
            .OrderBy(c => c.Order).Select(c => new SelectListItem(c.Board.Title + " · " + c.Title, c.Id.ToString())).ToListAsync();
        var workspaceId = await db.Projects.Where(p => p.Id == model.ProjectId && !p.IsArchived)
            .Select(p => (int?)p.WorkspaceId).FirstOrDefaultAsync();
        model.Users = await db.Users.AsNoTracking().Where(u => workspaceId != null && u.WorkspaceId == workspaceId)
            .OrderBy(u => u.FullName).Select(u => new SelectListItem(u.FullName, u.Id.ToString())).ToListAsync();
        model.Labels = await db.Labels.AsNoTracking().Where(l => l.ProjectId == model.ProjectId && !l.Project.IsArchived)
            .OrderBy(l => l.Name).Select(l => new SelectListItem(l.Name, l.Id.ToString())).ToListAsync();
    }

    public async Task<TaskFormViewModel?> GetEditModelAsync(int id)
    {
        var task = await ActiveTasks().Include(t => t.TaskAssignees).Include(t => t.TaskLabels)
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
        await PopulateChoicesAsync(model);
        return model;
    }

    public async Task<IReadOnlyList<string>> SaveAsync(TaskFormViewModel model, bool isEdit)
    {

        var errors = new List<string>();
        var task = isEdit
            ? await ActiveTasks().Include(t => t.TaskAssignees).Include(t => t.TaskLabels).FirstOrDefaultAsync(t => t.Id == model.Id)
            : null;
        if (isEdit && task is null) { errors.Add("Task was not found."); return errors; }
        var projectId = isEdit ? task!.ProjectId : model.ProjectId;
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId && !p.IsArchived);
        var column = await db.BoardColumns.Include(c => c.Board).FirstOrDefaultAsync(c => c.Id == model.BoardColumnId);
        if (string.IsNullOrWhiteSpace(model.Title)) errors.Add("Task title is required.");
        else if (model.Title.Length > 200) errors.Add("Task title cannot exceed 200 characters.");
        if (model.Description?.Length > 4000) errors.Add("Task description cannot exceed 4,000 characters.");
        if (!Enum.IsDefined(typeof(TaskPriority.Taskpriority), model.Priority)) errors.Add("Choose a supported task priority.");
        if (model.EstimatedTime is < 0 or > 999999.99m) errors.Add("Estimated time must be between 0 and 999,999.99 hours.");
        if (project is null || column is null || column.Board.ProjectId != projectId || column.IsArchived || column.Board.IsArchived)
            errors.Add("Choose a column on an active board in this project.");
        if (isEdit && model.ProjectId != projectId) errors.Add("A task cannot change project through the edit form.");
        var assigneeIds = isEdit ? model.AssigneeIds.Distinct().ToList() : new List<int>();
        if (project is not null && assigneeIds.Any() &&
            await db.Users.CountAsync(u => assigneeIds.Contains(u.Id) && u.WorkspaceId == project.WorkspaceId) != assigneeIds.Count)
            errors.Add("Assignees must be members of the project workspace.");
        if (!isEdit && project is not null && !await db.Users.AnyAsync(u => u.Id == project.CreatedByUserId && u.WorkspaceId == project.WorkspaceId))
            errors.Add("This project has no valid workspace creator to use until sign-in is available.");
        if (await db.Labels.CountAsync(l => model.LabelIds.Contains(l.Id) && l.ProjectId == projectId) != model.LabelIds.Distinct().Count())
            errors.Add("Choose labels belonging to this project.");
        if (errors.Count > 0) return errors;

        await using var transaction = await db.Database.BeginTransactionAsync();
        var oldColumnId = task?.BoardColumnId;
        if (task is null)
        {
            task = new AllTask { ProjectId = projectId, CreatedByUserId = project!.CreatedByUserId };
            db.Tasks.Add(task);
        }
        if (!isEdit || oldColumnId != model.BoardColumnId)
            task.Position = (await ActiveTasks().Where(t => t.BoardColumnId == model.BoardColumnId)
                .Select(t => (int?)t.Position).MaxAsync() ?? -1) + 1;
        task.Title = model.Title.Trim(); task.Description = model.Description; task.BoardColumnId = model.BoardColumnId;
        task.Priority = (TaskPriority.Taskpriority)model.Priority; task.DueDate = model.DueDate; task.EstimatedTime = model.EstimatedTime;
        if (isEdit) { db.TaskAssignees.RemoveRange(task.TaskAssignees); db.TaskLabels.RemoveRange(task.TaskLabels); }
        await db.SaveChangesAsync();
        if (isEdit && oldColumnId != model.BoardColumnId)
        {
            var oldColumnTasks = await ActiveTasksInColumnAsync(oldColumnId!.Value, task.Id);
            SetTaskPositions(oldColumnTasks);
        }
        foreach (var userId in assigneeIds) db.TaskAssignees.Add(new TaskAssignee { TaskId = task.Id, UserId = userId, AssignedAt = DateTime.UtcNow });
        foreach (var labelId in model.LabelIds.Distinct()) db.TaskLabels.Add(new TaskLabel { TaskId = task.Id, LabelId = labelId });
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        model.Id = task.Id;
        return errors;
    }

    public async Task<AllTask?> GetDetailsAsync(int id, bool includeArchived = false) => await (includeArchived ? db.Tasks : ActiveTasks()).AsNoTracking()
        .Include(t => t.projects).ThenInclude(p => p.CustomFields).Include(t => t.BoardColumn).Include(t => t.CreatedByUser)
        .Include(t => t.TaskAssignees).ThenInclude(a => a.User).Include(t => t.TaskLabels).ThenInclude(l => l.labels)
        .Include(t => t.subtasks.OrderBy(s => s.Position))
        .Include(t => t.comments.OrderByDescending(c => c.CreatedAt)).ThenInclude(c => c.User)
        .Include(t => t.customFieldValues).ThenInclude(v => v.CustomField)
        .Include(t => t.Attachments).ThenInclude(a => a.UploadedByUser).FirstOrDefaultAsync(t => t.Id == id);

    public async Task<TaskDetailsData> GetDetailsPageAsync(int id, bool includeArchived = false)
    {
        var task = await GetDetailsAsync(id, includeArchived);
        var projects = await db.Projects.AsNoTracking().Where(p => !p.IsArchived).OrderBy(p => p.Name).ToListAsync();
        var columns = await db.BoardColumns.AsNoTracking().Where(c => !c.IsArchived && !c.Board.IsArchived && !c.Board.Project.IsArchived)
            .Include(c => c.Board).OrderBy(c => c.Board.ProjectId).ThenBy(c => c.Order).ToListAsync();
        var users = await db.Users.AsNoTracking().Include(u => u.workSpaces).OrderBy(u => u.FullName).ToListAsync();
        return new(task, projects, columns, users);
    }

    public async Task<bool> DeleteAsync(int id)
    {
        var task = await db.Tasks.Include(t => t.TaskLabels).Include(t => t.Attachments).FirstOrDefaultAsync(t => t.Id == id);
        if (task is null) return false;
        var attachmentPaths = task.Attachments.Select(attachment => ResolveAttachmentPath(attachment.StorageKey)).ToList();
        db.TaskLabels.RemoveRange(task.TaskLabels); db.Tasks.Remove(task); await db.SaveChangesAsync();
        foreach (var path in attachmentPaths) if (File.Exists(path)) File.Delete(path);
        return true;
    }

    public async Task<(bool Success, string? Error)> MoveToProjectAsync(int id, int projectId, int columnId)
    {
        var task = await ActiveTasks().Include(t => t.TaskLabels).Include(t => t.customFieldValues).FirstOrDefaultAsync(t => t.Id == id);
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId && !p.IsArchived);
        var column = await db.BoardColumns.Include(c => c.Board).FirstOrDefaultAsync(c => c.Id == columnId);
        if (task is null || project is null || column is null || column.Board.ProjectId != projectId || column.IsArchived || column.Board.IsArchived)
            return (false, "Choose a valid destination project and column.");
        var memberIds = await db.Users.Where(u => u.WorkspaceId == project.WorkspaceId).Select(u => u.Id).ToListAsync();
        var assignedIds = await db.TaskAssignees.Where(a => a.TaskId == id).Select(a => a.UserId).ToListAsync();
        if (assignedIds.Except(memberIds).Any()) return (false, "Remove assignees who are not members of the destination workspace before moving this task.");
        await using var transaction = await db.Database.BeginTransactionAsync();
        var oldColumnId = task.BoardColumnId;
        task.ProjectId = project.Id;
        task.BoardColumnId = column.Id;
        task.Position = (await ActiveTasks().Where(t => t.BoardColumnId == column.Id && t.Id != task.Id)
            .Select(t => (int?)t.Position).MaxAsync() ?? -1) + 1;
        db.TaskLabels.RemoveRange(task.TaskLabels); db.TaskCustomFieldValues.RemoveRange(task.customFieldValues);
        await db.SaveChangesAsync();
        var oldColumnTasks = await ActiveTasksInColumnAsync(oldColumnId, task.Id);
        SetTaskPositions(oldColumnTasks);
        await db.SaveChangesAsync(); await transaction.CommitAsync(); return (true, null);
    }

    public async Task<int?> CopyToProjectAsync(int id, int projectId, int columnId)
    {
        var source = await ActiveTasks().Include(t => t.subtasks).Include(t => t.TaskAssignees)
            .Include(t => t.TaskLabels).ThenInclude(l => l.labels)
            .Include(t => t.customFieldValues).ThenInclude(v => v.CustomField).FirstOrDefaultAsync(t => t.Id == id);
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId && !p.IsArchived);
        var column = await db.BoardColumns.Include(c => c.Board).FirstOrDefaultAsync(c => c.Id == columnId);
        if (source is null || project is null || column is null || column.Board.ProjectId != projectId || column.IsArchived || column.Board.IsArchived) return null;
        if (!await db.Users.AnyAsync(u => u.Id == project.CreatedByUserId && u.WorkspaceId == project.WorkspaceId)) return null;
        await using var transaction = await db.Database.BeginTransactionAsync();
        var copy = new AllTask { Title = source.Title, Description = source.Description, ProjectId = project.Id,
            BoardColumnId = column.Id, CreatedByUserId = project.CreatedByUserId, Priority = source.Priority,
            DueDate = source.DueDate, EstimatedTime = source.EstimatedTime };
        copy.Position = (await ActiveTasks().Where(t => t.BoardColumnId == column.Id)
            .Select(t => (int?)t.Position).MaxAsync() ?? -1) + 1;
        db.Tasks.Add(copy); await db.SaveChangesAsync();
        foreach (var subtask in source.subtasks) db.SubTasks.Add(new SubTask { TaskId = copy.Id, Title = subtask.Title, Position = subtask.Position, CreatedAt = DateTime.UtcNow });
        var labels = await db.Labels.Where(l => l.ProjectId == project.Id).ToListAsync();
        foreach (var label in source.TaskLabels.Select(l => labels.FirstOrDefault(x => x.Name == l.labels.Name)).Where(x => x is not null))
            db.TaskLabels.Add(new TaskLabel { TaskId = copy.Id, LabelId = label!.Id });
        var memberIds = await db.Users.Where(u => u.WorkspaceId == project.WorkspaceId).Select(u => u.Id).ToListAsync();
        foreach (var assignee in source.TaskAssignees.Where(a => memberIds.Contains(a.UserId)))
            db.TaskAssignees.Add(new TaskAssignee { TaskId = copy.Id, UserId = assignee.UserId, AssignedAt = DateTime.UtcNow });
        var fields = await db.CustomFields.Where(f => f.ProjectId == project.Id).ToListAsync();
        foreach (var value in source.customFieldValues)
        { var field = fields.FirstOrDefault(f => f.Name == value.CustomField.Name); if (field is not null) db.TaskCustomFieldValues.Add(new TaskCustomFieldValue { TaskId = copy.Id, CustomFieldId = field.Id, Value = value.Value }); }
        await db.SaveChangesAsync(); await transaction.CommitAsync(); return copy.Id;
    }

    public async Task<bool> SetCustomFieldAsync(int taskId, int fieldId, string? value)
    {
        var task = await ActiveTasks().Include(t => t.projects).FirstOrDefaultAsync(t => t.Id == taskId);
        var field = task is null ? null : await db.CustomFields.FirstOrDefaultAsync(f => f.Id == fieldId && f.ProjectId == task.ProjectId);
        if (task is null || task.projects.IsArchived || field is null) return false;
        var normalized = value?.Trim();
        if (field.IsRequired && string.IsNullOrWhiteSpace(normalized)) return false;
        if (string.IsNullOrEmpty(normalized)) normalized = null;
        if (normalized?.Length > 4000) return false;
        if (!IsValidCustomFieldValue(field.DataType, normalized)) return false;
        var item = await db.TaskCustomFieldValues.FirstOrDefaultAsync(v => v.TaskId == taskId && v.CustomFieldId == fieldId);
        if (item is null) db.TaskCustomFieldValues.Add(new TaskCustomFieldValue { TaskId = taskId, CustomFieldId = fieldId, Value = normalized }); else item.Value = normalized;
        await db.SaveChangesAsync(); return true;
    }

    public async Task<bool> AddSubtaskAsync(int taskId, string title)
    {
        var task = await ActiveTasks().Include(t => t.projects).FirstOrDefaultAsync(t => t.Id == taskId);
        if (task is null || task.projects.IsArchived || string.IsNullOrWhiteSpace(title) || title.Trim().Length > 200) return false;
        var position = await db.SubTasks.Where(s => s.TaskId == taskId).Select(s => (int?)s.Position).MaxAsync() ?? -1;
        db.SubTasks.Add(new SubTask { TaskId = taskId, Title = title.Trim(), Position = position + 1, CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync(); return true;
    }

    public async Task<bool> UpdateSubtaskAsync(int taskId, int subtaskId, string title)
    {
        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > 200) return false;
        var subtask = await db.SubTasks.Include(s => s.Task).ThenInclude(t => t.projects)
            .FirstOrDefaultAsync(s => s.Id == subtaskId && s.TaskId == taskId && !s.Task.IsArchived && !s.Task.projects.IsArchived);
        if (subtask is null) return false;
        subtask.Title = title.Trim();
        await db.SaveChangesAsync();
        return true;
    }

    public async Task<bool> DeleteSubtaskAsync(int taskId, int subtaskId)
    {
        var taskIsActive = await ActiveTasks().AnyAsync(t => t.Id == taskId);
        if (!taskIsActive) return false;
        var subtask = await db.SubTasks.FirstOrDefaultAsync(s => s.Id == subtaskId && s.TaskId == taskId);
        if (subtask is null) return false;
        var removedPosition = subtask.Position;
        db.SubTasks.Remove(subtask);
        await db.SaveChangesAsync();
        var remaining = await db.SubTasks.Where(s => s.TaskId == taskId && s.Position > removedPosition)
            .OrderBy(s => s.Position).ToListAsync();
        foreach (var item in remaining) item.Position--;
        await db.SaveChangesAsync();
        return true;
    }

    public async Task<bool> ReorderSubtaskAsync(int taskId, int subtaskId, int destinationPosition)
    {
        if (!await ActiveTasks().AnyAsync(t => t.Id == taskId)) return false;
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var subtasks = await db.SubTasks.Where(s => s.TaskId == taskId).OrderBy(s => s.Position).ThenBy(s => s.Id).ToListAsync();
        var subtask = subtasks.FirstOrDefault(s => s.Id == subtaskId);
        if (subtask is null) return false;
        subtasks.Remove(subtask);
        subtasks.Insert(Math.Clamp(destinationPosition, 0, subtasks.Count), subtask);
        for (var index = 0; index < subtasks.Count; index++) subtasks[index].Position = index;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return true;
    }

    public async Task<int?> ToggleSubtaskAsync(int id)
    {
        var item = await db.SubTasks.Include(s => s.Task).ThenInclude(t => t.projects)
            .FirstOrDefaultAsync(s => s.Id == id && !s.Task.IsArchived && !s.Task.projects.IsArchived &&
                !s.Task.BoardColumn.IsArchived && !s.Task.BoardColumn.Board.IsArchived);
        if (item is null) return null;
        item.IsCompleted = !item.IsCompleted;
        await db.SaveChangesAsync();
        return item.TaskId;
    }

    public async Task<Attachment?> UploadAttachmentAsync(int taskId, int uploadedByUserId, IFormFile? file)
    {
        if (file is null || file.Length <= 0 || file.Length > MaxAttachmentSize()) return null;
        var extension = Path.GetExtension(Path.GetFileName(file.FileName)).ToLowerInvariant();
        if (!AllowedAttachmentExtensions().Contains(extension)) return null;
        var task = await ActiveTasks().Include(t => t.projects).FirstOrDefaultAsync(t => t.Id == taskId);
        if (task is null || !await db.Users.AnyAsync(u => u.Id == uploadedByUserId && u.WorkspaceId == task.projects.WorkspaceId)) return null;

        var originalName = Path.GetFileName(file.FileName);
        if (string.IsNullOrWhiteSpace(originalName) || originalName.Length > 255) return null;
        var storedName = $"{Guid.NewGuid():N}{extension}";
        var storageRoot = GetAttachmentRoot();
        Directory.CreateDirectory(storageRoot);
        var path = ResolveAttachmentPath(storedName);
        try
        {
            await using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await file.CopyToAsync(stream);
            var attachment = new Attachment
            {
                TaskId = taskId, UploadedByUserId = uploadedByUserId, FileName = originalName,
                StoredFileName = storedName, StorageKey = storedName,
                ContentType = string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType,
                FileSize = file.Length, UploadedAt = DateTime.UtcNow
            };
            db.Attachments.Add(attachment);
            await db.SaveChangesAsync();
            return attachment;
        }
        catch
        {
            if (File.Exists(path)) File.Delete(path);
            throw;
        }
    }

    public async Task<(Stream? Content, string ContentType, string FileName)> DownloadAttachmentAsync(int taskId, int attachmentId)
    {
        var attachment = await db.Attachments.AsNoTracking().FirstOrDefaultAsync(a => a.Id == attachmentId && a.TaskId == taskId);
        if (attachment is null) return (null, "application/octet-stream", string.Empty);
        var path = ResolveAttachmentPath(attachment.StorageKey);
        if (!File.Exists(path)) return (null, "application/octet-stream", string.Empty);
        return (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read),
            string.IsNullOrWhiteSpace(attachment.ContentType) ? "application/octet-stream" : attachment.ContentType,
            Path.GetFileName(attachment.FileName));
    }

    public async Task<bool> DeleteAttachmentAsync(int taskId, int attachmentId)
    {
        if (!await ActiveTasks().AnyAsync(t => t.Id == taskId)) return false;
        var attachment = await db.Attachments.FirstOrDefaultAsync(a => a.Id == attachmentId && a.TaskId == taskId);
        if (attachment is null) return false;
        var path = ResolveAttachmentPath(attachment.StorageKey);
        db.Attachments.Remove(attachment);
        await db.SaveChangesAsync();
        if (File.Exists(path)) File.Delete(path);
        return true;
    }

    public long MaxAttachmentSize() => Math.Clamp(configuration.GetValue<long?>("Attachments:MaxFileSizeBytes") ?? 10_485_760, 1, 100_000_000);

    private HashSet<string> AllowedAttachmentExtensions() =>
        (configuration.GetSection("Attachments:AllowedExtensions").Get<string[]>() ?? [".pdf", ".png", ".jpg", ".jpeg", ".doc", ".docx", ".xls", ".xlsx", ".txt", ".csv"])
        .Select(extension => extension.StartsWith('.') ? extension.ToLowerInvariant() : "." + extension.ToLowerInvariant())
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private string GetAttachmentRoot()
    {
        var configuredPath = configuration["Attachments:StoragePath"] ?? "App_Data/TaskAttachments";
        var root = Path.GetFullPath(Path.IsPathRooted(configuredPath) ? configuredPath : Path.Combine(environment.ContentRootPath, configuredPath));
        var webRoot = Path.GetFullPath(environment.WebRootPath ?? Path.Combine(environment.ContentRootPath, "wwwroot"));
        if (root.Equals(webRoot, StringComparison.OrdinalIgnoreCase) || root.StartsWith(webRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Attachment storage must be outside wwwroot.");
        return root;
    }

    private string ResolveAttachmentPath(string storageKey)
    {
        if (string.IsNullOrWhiteSpace(storageKey) || Path.GetFileName(storageKey) != storageKey)
            throw new InvalidOperationException("Attachment storage key is invalid.");
        var root = GetAttachmentRoot();
        var path = Path.GetFullPath(Path.Combine(root, storageKey));
        if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Attachment storage key is invalid.");
        return path;
    }

    public async Task<bool> AddCommentAsync(int taskId, string content, int? userId)
    {
        var task = await ActiveTasks().Include(t => t.projects).FirstOrDefaultAsync(t => t.Id == taskId);
        if (task is null || task.projects.IsArchived || userId is null || string.IsNullOrWhiteSpace(content) || content.Trim().Length > 4000 ||
            !await db.Users.AnyAsync(u => u.Id == userId && u.WorkspaceId == task.projects.WorkspaceId)) return false;
        db.Comments.Add(new Comments { TaskId = taskId, UserId = userId.Value, Content = content.Trim(), CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync(); return true;
    }

    public async Task<TaskListData> GetListAsync(string? search, int? projectId, int? assigneeId, int? priority, int? status, int? labelId, DateTime? dueBefore, bool archived = false)
    {
        var query = (archived ? db.Tasks.Where(t => t.IsArchived) : ActiveTasks()).AsNoTracking().Include(t => t.projects).Include(t => t.BoardColumn)
            .Include(t => t.TaskAssignees).ThenInclude(a => a.User).Include(t => t.TaskLabels).ThenInclude(l => l.labels).AsQueryable();
        if (!string.IsNullOrWhiteSpace(search)) query = query.Where(t => t.Title.Contains(search));
        if (projectId.HasValue) query = query.Where(t => t.ProjectId == projectId);
        if (assigneeId.HasValue) query = query.Where(t => t.TaskAssignees.Any(a => a.UserId == assigneeId));
        if (priority.HasValue) query = query.Where(t => (int)t.Priority == priority);
        if (status.HasValue) query = query.Where(t => (int)t.BoardColumn.Status == status);
        if (labelId.HasValue) query = query.Where(t => t.TaskLabels.Any(l => l.LabelId == labelId));
        if (dueBefore.HasValue) query = query.Where(t => t.DueDate != null && t.DueDate <= dueBefore);
        return new TaskListData(await query.OrderBy(t => t.DueDate).ThenBy(t => t.Title).ToListAsync(),
            await db.Projects.AsNoTracking().Where(p => !p.IsArchived).OrderBy(p => p.Name).ToListAsync(),
            await db.Users.AsNoTracking().OrderBy(u => u.FullName).ToListAsync(),
            await db.Labels.AsNoTracking().Where(l => !l.Project.IsArchived).OrderBy(l => l.Name).ToListAsync());
    }

    public async Task<bool> ArchiveAsync(int taskId, int projectId)
    {
        var task = await ActiveTasks().FirstOrDefaultAsync(t => t.Id == taskId && t.ProjectId == projectId);
        if (task is null) return false;
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var columnId = task.BoardColumnId;
        task.IsArchived = true;
        task.ArchivedAt = DateTime.UtcNow;
        task.ArchivedByUserId = null;
        await db.SaveChangesAsync();
        SetTaskPositions(await ActiveTasksInColumnAsync(columnId, task.Id));
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return true;
    }

    public async Task<bool> RestoreAsync(int taskId, int projectId)
    {
        var task = await db.Tasks.Include(t => t.projects).Include(t => t.BoardColumn).ThenInclude(c => c.Board)
            .FirstOrDefaultAsync(t => t.Id == taskId && t.ProjectId == projectId && t.IsArchived);
        if (task is null || task.projects.IsArchived || task.BoardColumn.IsArchived || task.BoardColumn.Board.IsArchived) return false;
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var columnTasks = await ActiveTasksInColumnAsync(task.BoardColumnId, task.Id);
        var insertAt = Math.Clamp(task.Position, 0, columnTasks.Count);
        task.IsArchived = false;
        task.ArchivedAt = null;
        task.ArchivedByUserId = null;
        columnTasks.Insert(insertAt, task);
        SetTaskPositions(columnTasks);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return true;
    }

    private async Task<List<AllTask>> ActiveTasksInColumnAsync(int columnId, int excludeTaskId) => await ActiveTasks()
        .Where(task => task.BoardColumnId == columnId && task.Id != excludeTaskId)
        .OrderBy(task => task.Position).ThenBy(task => task.Id).ToListAsync();

    private static void SetTaskPositions(IReadOnlyList<AllTask> tasks)
    { for (var index = 0; index < tasks.Count; index++) tasks[index].Position = index; }

    private IQueryable<AllTask> ActiveTasks() => db.Tasks.Where(task =>
        !task.IsArchived && !task.projects.IsArchived && !task.BoardColumn.IsArchived && !task.BoardColumn.Board.IsArchived);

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

public sealed record TaskListData(IReadOnlyList<AllTask> Tasks, IReadOnlyList<Models.Project> Projects,
    IReadOnlyList<Models.User> Users, IReadOnlyList<Label> Labels);
public sealed record TaskDetailsData(AllTask? Task, IReadOnlyList<Models.Project> Projects,
    IReadOnlyList<BoardColumn> DestinationColumns, IReadOnlyList<Models.User> CreatorUsers);
