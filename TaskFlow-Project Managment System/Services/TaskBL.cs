using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Context;
using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Models.ViewModels;
using TaskFlow_Project_Managment_System.Models.Enums;
using System.Globalization;

namespace TaskFlow_Project_Managment_System.Services;

public sealed class TaskBL(WorkFlowContext db)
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
            EstimatedTime = task.EstimatedTime, AssigneeIds = task.TaskAssignees.Select(a => a.UserId).ToList(),
            LabelIds = task.TaskLabels.Select(l => l.LabelId).ToList()
        };
        await PopulateChoicesAsync(model);
        return model;
    }

    public async Task<IReadOnlyList<string>> SaveAsync(TaskFormViewModel model, bool isEdit, int? actorUserId)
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
        if (project is not null && model.AssigneeIds.Any() &&
            await db.Users.CountAsync(u => model.AssigneeIds.Contains(u.Id) && u.WorkspaceId == project.WorkspaceId) != model.AssigneeIds.Distinct().Count())
            errors.Add("Assignees must be members of the project workspace.");
        if (await db.Labels.CountAsync(l => model.LabelIds.Contains(l.Id) && l.ProjectId == projectId) != model.LabelIds.Distinct().Count())
            errors.Add("Choose labels belonging to this project.");
        if (errors.Count > 0) return errors;

        await using var transaction = await db.Database.BeginTransactionAsync();
        if (task is null)
        {
            if (actorUserId is null || !await db.Users.AnyAsync(u => u.Id == actorUserId && u.WorkspaceId == project!.WorkspaceId))
            { errors.Add("A signed-in workspace member is required to create tasks. This app does not currently provide a reliable signed-in user identity."); return errors; }
            task = new AllTask { ProjectId = projectId, CreatedByUserId = actorUserId.Value };
            db.Tasks.Add(task);
        }
        task.Title = model.Title.Trim(); task.Description = model.Description; task.BoardColumnId = model.BoardColumnId;
        task.Priority = (TaskPriority.Taskpriority)model.Priority; task.DueDate = model.DueDate; task.EstimatedTime = model.EstimatedTime;
        if (isEdit) { db.TaskAssignees.RemoveRange(task.TaskAssignees); db.TaskLabels.RemoveRange(task.TaskLabels); }
        await db.SaveChangesAsync();
        foreach (var userId in model.AssigneeIds.Distinct()) db.TaskAssignees.Add(new TaskAssignee { TaskId = task.Id, UserId = userId, AssignedAt = DateTime.UtcNow });
        foreach (var labelId in model.LabelIds.Distinct()) db.TaskLabels.Add(new TaskLabel { TaskId = task.Id, LabelId = labelId });
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        model.Id = task.Id;
        return errors;
    }

    public async Task<AllTask?> GetDetailsAsync(int id) => await ActiveTasks().AsNoTracking()
        .Include(t => t.projects).ThenInclude(p => p.CustomFields).Include(t => t.BoardColumn)
        .Include(t => t.TaskAssignees).ThenInclude(a => a.User).Include(t => t.TaskLabels).ThenInclude(l => l.labels)
        .Include(t => t.subtasks.OrderBy(s => s.Position))
        .Include(t => t.comments.OrderByDescending(c => c.CreatedAt)).ThenInclude(c => c.User)
        .Include(t => t.customFieldValues).ThenInclude(v => v.CustomField).FirstOrDefaultAsync(t => t.Id == id);

    public async Task<TaskDetailsData> GetDetailsPageAsync(int id)
    {
        var task = await GetDetailsAsync(id);
        var projects = await db.Projects.AsNoTracking().Where(p => !p.IsArchived).OrderBy(p => p.Name).ToListAsync();
        var columns = await db.BoardColumns.AsNoTracking().Where(c => !c.IsArchived && !c.Board.IsArchived && !c.Board.Project.IsArchived)
            .Include(c => c.Board).OrderBy(c => c.Board.ProjectId).ThenBy(c => c.Order).ToListAsync();
        return new(task, projects, columns);
    }

    public async Task<bool> DeleteAsync(int id)
    {
        var task = await ActiveTasks().Include(t => t.TaskLabels).FirstOrDefaultAsync(t => t.Id == id);
        if (task is null) return false;
        db.TaskLabels.RemoveRange(task.TaskLabels); db.Tasks.Remove(task); await db.SaveChangesAsync();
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
        task.ProjectId = project.Id; task.BoardColumnId = column.Id;
        db.TaskLabels.RemoveRange(task.TaskLabels); db.TaskCustomFieldValues.RemoveRange(task.customFieldValues);
        await db.SaveChangesAsync(); await transaction.CommitAsync(); return (true, null);
    }

    public async Task<int?> CopyToProjectAsync(int id, int projectId, int columnId, int? actorUserId)
    {
        var source = await ActiveTasks().Include(t => t.subtasks).Include(t => t.TaskAssignees)
            .Include(t => t.TaskLabels).ThenInclude(l => l.labels)
            .Include(t => t.customFieldValues).ThenInclude(v => v.CustomField).FirstOrDefaultAsync(t => t.Id == id);
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId && !p.IsArchived);
        var column = await db.BoardColumns.Include(c => c.Board).FirstOrDefaultAsync(c => c.Id == columnId);
        if (source is null || project is null || column is null || column.Board.ProjectId != projectId || column.IsArchived || column.Board.IsArchived) return null;
        if (actorUserId is null || !await db.Users.AnyAsync(u => u.Id == actorUserId && u.WorkspaceId == project.WorkspaceId)) return null;
        await using var transaction = await db.Database.BeginTransactionAsync();
        var copy = new AllTask { Title = source.Title, Description = source.Description, ProjectId = project.Id,
            BoardColumnId = column.Id, CreatedByUserId = actorUserId.Value, Priority = source.Priority,
            DueDate = source.DueDate, EstimatedTime = source.EstimatedTime };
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

    public async Task<bool> AddCommentAsync(int taskId, string content, int? userId)
    {
        var task = await ActiveTasks().Include(t => t.projects).FirstOrDefaultAsync(t => t.Id == taskId);
        if (task is null || task.projects.IsArchived || userId is null || string.IsNullOrWhiteSpace(content) || content.Trim().Length > 4000 ||
            !await db.Users.AnyAsync(u => u.Id == userId && u.WorkspaceId == task.projects.WorkspaceId)) return false;
        db.Comments.Add(new Comments { TaskId = taskId, UserId = userId.Value, Content = content.Trim(), CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync(); return true;
    }

    public async Task<TaskListData> GetListAsync(string? search, int? projectId, int? assigneeId, int? priority, int? status, int? labelId, DateTime? dueBefore)
    {
        var query = ActiveTasks().AsNoTracking().Include(t => t.projects).Include(t => t.BoardColumn)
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
    IReadOnlyList<BoardColumn> DestinationColumns);
