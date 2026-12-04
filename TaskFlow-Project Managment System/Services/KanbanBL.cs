using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Context;
using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Models.Enums;
using WorkflowStatus = TaskFlow_Project_Managment_System.Models.Enums.TaskStatus;

namespace TaskFlow_Project_Managment_System.Services;

public sealed class KanbanBL(WorkFlowContext db)
{
    public async Task<KanbanPageData> GetBoardAsync(int? projectId, int? boardId)
    {
        var projects = await db.Projects.AsNoTracking().OrderBy(p => p.Name).ToListAsync();
        if (!projectId.HasValue) return new(projects, null, null);
        var project = await db.Projects.AsNoTracking().Include(p => p.Boards).ThenInclude(b => b.Columns)
            .ThenInclude(c => c.Tasks).ThenInclude(t => t.TaskAssignees).ThenInclude(a => a.User)
            .Include(p => p.Boards).ThenInclude(b => b.Columns).ThenInclude(c => c.Tasks)
            .ThenInclude(t => t.TaskLabels).ThenInclude(l => l.labels)
            .FirstOrDefaultAsync(p => p.Id == projectId);
        if (project is null) return new(projects, null, null);
        var board = project.Boards.FirstOrDefault(b => b.Id == boardId) ?? project.Boards.FirstOrDefault(b => !b.IsArchived);
        return new(projects, project, board);
    }

    public async Task<int?> CreateBoardAsync(int projectId, string title, string? description)
    {
        if (string.IsNullOrWhiteSpace(title) || !await db.Projects.AnyAsync(p => p.Id == projectId)) return null;
        var board = new Board { ProjectId = projectId, Title = title.Trim(), Description = description, CreatedAt = DateTime.UtcNow };
        db.Boards.Add(board); await db.SaveChangesAsync();
        db.BoardColumns.AddRange(
            new BoardColumn { BoardId = board.Id, Title = "To Do", Order = 0, Status = WorkflowStatus.Taskstatus.ToDo },
            new BoardColumn { BoardId = board.Id, Title = "In Progress", Order = 1, Status = WorkflowStatus.Taskstatus.InProgress },
            new BoardColumn { BoardId = board.Id, Title = "Done", Order = 2, Status = WorkflowStatus.Taskstatus.Done });
        await db.SaveChangesAsync(); return board.Id;
    }

    public async Task<int?> CreateColumnAsync(int boardId, string title, int status)
    {
        var board = await db.Boards.FirstOrDefaultAsync(b => b.Id == boardId);
        if (board is null || string.IsNullOrWhiteSpace(title) || !Enum.IsDefined(typeof(WorkflowStatus.Taskstatus), status)) return null;
        var order = (await db.BoardColumns.Where(c => c.BoardId == boardId).Select(c => (int?)c.Order).MaxAsync() ?? -1) + 1;
        db.BoardColumns.Add(new BoardColumn { BoardId = boardId, Title = title.Trim(), Order = order, Status = (WorkflowStatus.Taskstatus)status });
        await db.SaveChangesAsync(); return board.ProjectId;
    }

    public async Task<int?> UpdateBoardAsync(int boardId, string title, string? description)
    { var board = await db.Boards.FirstOrDefaultAsync(b => b.Id == boardId); if (board is null || string.IsNullOrWhiteSpace(title)) return null; board.Title = title.Trim(); board.Description = description; await db.SaveChangesAsync(); return board.ProjectId; }

    public async Task<bool> CreateLabelAsync(int projectId, string name, string color)
    {
        if (!await db.Projects.AnyAsync(p => p.Id == projectId) || string.IsNullOrWhiteSpace(name) || name.Length > 50 || !System.Text.RegularExpressions.Regex.IsMatch(color, "^#[0-9a-fA-F]{6}$") || await db.Labels.AnyAsync(l => l.ProjectId == projectId && l.Name == name.Trim())) return false;
        db.Labels.Add(new Label { ProjectId = projectId, Name = name.Trim(), Color = color }); await db.SaveChangesAsync(); return true;
    }

    public async Task<bool> CreateCustomFieldAsync(int projectId, string name, int type, bool required)
    {
        if (!await db.Projects.AnyAsync(p => p.Id == projectId) || string.IsNullOrWhiteSpace(name) || name.Length > 100 || !Enum.IsDefined(typeof(CustomFieldType), type) || await db.CustomFields.AnyAsync(f => f.ProjectId == projectId && f.Name == name.Trim())) return false;
        db.CustomFields.Add(new CustomField { ProjectId = projectId, Name = name.Trim(), DataType = (CustomFieldType)type, IsRequired = required }); await db.SaveChangesAsync(); return true;
    }

    public async Task<int?> UpdateColumnAsync(int columnId, string title, int? status)
    { var column = await db.BoardColumns.Include(c => c.Board).FirstOrDefaultAsync(c => c.Id == columnId); if (column is null || string.IsNullOrWhiteSpace(title) || (status.HasValue && !Enum.IsDefined(typeof(WorkflowStatus.Taskstatus), status.Value))) return null; column.Title = title.Trim(); if (status.HasValue) column.Status = (WorkflowStatus.Taskstatus)status.Value; await db.SaveChangesAsync(); return column.Board.ProjectId; }

    public async Task<int?> ReorderColumnAsync(int columnId, int direction)
    {
        var column = await db.BoardColumns.FirstOrDefaultAsync(c => c.Id == columnId);
        if (column is null || Math.Abs(direction) != 1) return null;
        var other = await db.BoardColumns.FirstOrDefaultAsync(c => c.BoardId == column.BoardId && c.Order == column.Order + direction);
        if (other is not null) { var oldOrder = column.Order; column.Order = await db.BoardColumns.Where(c => c.BoardId == column.BoardId).MaxAsync(c => c.Order) + 1; await db.SaveChangesAsync(); other.Order = oldOrder; column.Order = oldOrder + direction; await db.SaveChangesAsync(); }
        return await db.Boards.Where(b => b.Id == column.BoardId).Select(b => (int?)b.ProjectId).FirstOrDefaultAsync();
    }

    public async Task<(int? ProjectId, bool Found, bool HasTasks)> DeleteColumnAsync(int id)
    { var c = await db.BoardColumns.Include(c => c.Tasks).Include(c => c.Board).FirstOrDefaultAsync(c => c.Id == id); if (c is null) return (null, false, false); if (c.Tasks.Count > 0) return (c.Board.ProjectId, true, true); var pid = c.Board.ProjectId; db.BoardColumns.Remove(c); await db.SaveChangesAsync(); return (pid, true, false); }

    public async Task<int?> ToggleColumnAsync(int id)
    { var c = await db.BoardColumns.Include(c => c.Board).FirstOrDefaultAsync(c => c.Id == id); if (c is null) return null; c.IsArchived = !c.IsArchived; c.ArchivedAt = c.IsArchived ? DateTime.UtcNow : null; await db.SaveChangesAsync(); return c.Board.ProjectId; }

    public async Task<int?> ToggleBoardAsync(int id)
    { var b = await db.Boards.FirstOrDefaultAsync(b => b.Id == id); if (b is null) return null; b.IsArchived = !b.IsArchived; b.ArchivedAt = b.IsArchived ? DateTime.UtcNow : null; await db.SaveChangesAsync(); return b.ProjectId; }

    public async Task<(int? ProjectId, bool Found, bool HasTasks)> DeleteBoardAsync(int id)
    { var b = await db.Boards.Include(b => b.Columns).ThenInclude(c => c.Tasks).FirstOrDefaultAsync(b => b.Id == id); if (b is null) return (null, false, false); if (b.Columns.Any(c => c.Tasks.Count > 0)) return (b.ProjectId, true, true); var projectId = b.ProjectId; db.Boards.Remove(b); await db.SaveChangesAsync(); return (projectId, true, false); }

    public async Task<bool> MoveTaskAsync(int taskId, int columnId)
    { var task = await db.Tasks.FirstOrDefaultAsync(t => t.Id == taskId); var column = await db.BoardColumns.Include(c => c.Board).FirstOrDefaultAsync(c => c.Id == columnId); if (task is null || column is null || column.IsArchived || column.Board.IsArchived || column.Board.ProjectId != task.ProjectId) return false; task.BoardColumnId = column.Id; await db.SaveChangesAsync(); return true; }
}

public sealed record KanbanPageData(IReadOnlyList<Models.Project> Projects, Models.Project? Project, Board? Board);
