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
        var projects = await db.Projects.AsNoTracking().Where(p => !p.IsArchived).OrderBy(p => p.Name).ToListAsync();
        if (!projectId.HasValue) return new(projects, null, null);
        var project = await db.Projects.AsNoTracking().Include(p => p.Boards).ThenInclude(b => b.Columns)
            .ThenInclude(c => c.Tasks).ThenInclude(t => t.TaskAssignees).ThenInclude(a => a.User)
            .Include(p => p.Boards).ThenInclude(b => b.Columns).ThenInclude(c => c.Tasks)
            .ThenInclude(t => t.TaskLabels).ThenInclude(l => l.labels)
            .FirstOrDefaultAsync(p => p.Id == projectId);
        if (project is null || project.IsArchived) return new(projects, null, null);
        foreach (var boardItem in project.Boards)
        foreach (var column in boardItem.Columns)
            column.Tasks = column.Tasks.Where(task => !task.IsArchived && !boardItem.IsArchived && !column.IsArchived)
                .OrderBy(task => task.Position).ThenBy(task => task.Id).ToList();
        var board = project.Boards.FirstOrDefault(b => !b.IsArchived && b.Id == boardId)
            ?? project.Boards.FirstOrDefault(b => !b.IsArchived);
        return new(projects, project, board);
    }

    public async Task<int?> CreateBoardAsync(int projectId, string title, string? description)
    {
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId && !p.IsArchived);
        if (project is null || string.IsNullOrWhiteSpace(title) || title.Trim().Length > 150 || description?.Length > 500) return null;
        var board = new Board { ProjectId = projectId, Title = title.Trim(), Description = description, CreatedAt = DateTime.UtcNow };
        await using var transaction = await db.Database.BeginTransactionAsync();
        db.Boards.Add(board); await db.SaveChangesAsync();
        db.BoardColumns.AddRange(
            new BoardColumn { BoardId = board.Id, Title = "To Do", Order = 0, Status = WorkflowStatus.Taskstatus.ToDo },
            new BoardColumn { BoardId = board.Id, Title = "In Progress", Order = 1, Status = WorkflowStatus.Taskstatus.InProgress },
            new BoardColumn { BoardId = board.Id, Title = "Done", Order = 2, Status = WorkflowStatus.Taskstatus.Done });
        await db.SaveChangesAsync(); await transaction.CommitAsync(); return board.Id;
    }

    public async Task<int?> CreateColumnAsync(int boardId, string title, int status)
    {
        var board = await db.Boards.Include(b => b.Project).FirstOrDefaultAsync(b => b.Id == boardId);
        if (board is null || board.IsArchived || board.Project.IsArchived || string.IsNullOrWhiteSpace(title) || title.Trim().Length > 100 || !Enum.IsDefined(typeof(WorkflowStatus.Taskstatus), status)) return null;
        var order = (await db.BoardColumns.Where(c => c.BoardId == boardId).Select(c => (int?)c.Order).MaxAsync() ?? -1) + 1;
        db.BoardColumns.Add(new BoardColumn { BoardId = boardId, Title = title.Trim(), Order = order, Status = (WorkflowStatus.Taskstatus)status });
        await db.SaveChangesAsync(); return board.ProjectId;
    }

    public async Task<int?> UpdateBoardAsync(int boardId, string title, string? description)
    {
        var board = await db.Boards.Include(b => b.Project).FirstOrDefaultAsync(b => b.Id == boardId);
        if (board is null || board.IsArchived || board.Project.IsArchived || string.IsNullOrWhiteSpace(title) || title.Trim().Length > 150 || description?.Length > 500) return null;
        board.Title = title.Trim(); board.Description = description; await db.SaveChangesAsync(); return board.ProjectId;
    }

    public async Task<bool> CreateLabelAsync(int projectId, string name, string color)
    {
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && !p.IsArchived) || string.IsNullOrWhiteSpace(name) || name.Trim().Length > 50 || !System.Text.RegularExpressions.Regex.IsMatch(color, "^#[0-9a-fA-F]{6}$") || await db.Labels.AnyAsync(l => l.ProjectId == projectId && l.Name == name.Trim())) return false;
        db.Labels.Add(new Label { ProjectId = projectId, Name = name.Trim(), Color = color }); await db.SaveChangesAsync(); return true;
    }

    public async Task<bool> CreateCustomFieldAsync(int projectId, string name, int type, bool required)
    {
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && !p.IsArchived) || string.IsNullOrWhiteSpace(name) || name.Trim().Length > 100 || !Enum.IsDefined(typeof(CustomFieldType), type) || await db.CustomFields.AnyAsync(f => f.ProjectId == projectId && f.Name == name.Trim())) return false;
        db.CustomFields.Add(new CustomField { ProjectId = projectId, Name = name.Trim(), DataType = (CustomFieldType)type, IsRequired = required }); await db.SaveChangesAsync(); return true;
    }

    public async Task<int?> UpdateColumnAsync(int columnId, string title, int? status)
    {
        var column = await db.BoardColumns.Include(c => c.Board).ThenInclude(b => b.Project).FirstOrDefaultAsync(c => c.Id == columnId);
        if (column is null || column.IsArchived || column.Board.IsArchived || column.Board.Project.IsArchived || string.IsNullOrWhiteSpace(title) || title.Trim().Length > 100 || (status.HasValue && !Enum.IsDefined(typeof(WorkflowStatus.Taskstatus), status.Value))) return null;
        column.Title = title.Trim(); if (status.HasValue) column.Status = (WorkflowStatus.Taskstatus)status.Value; await db.SaveChangesAsync(); return column.Board.ProjectId;
    }

    public async Task<int?> ReorderColumnAsync(int columnId, int direction)
    {
        var column = await db.BoardColumns.Include(c => c.Board).ThenInclude(b => b.Project).FirstOrDefaultAsync(c => c.Id == columnId);
        if (column is null || column.IsArchived || column.Board.IsArchived || column.Board.Project.IsArchived || direction is not (-1 or 1)) return null;
        var other = await db.BoardColumns.FirstOrDefaultAsync(c => c.BoardId == column.BoardId && c.Order == column.Order + direction);
        if (other is not null)
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            try
            {
                var oldOrder = column.Order;
                column.Order = await db.BoardColumns.Where(c => c.BoardId == column.BoardId).MaxAsync(c => c.Order) + 1;
                await db.SaveChangesAsync();
                other.Order = oldOrder; column.Order = oldOrder + direction;
                await db.SaveChangesAsync(); await transaction.CommitAsync();
            }
            catch { await transaction.RollbackAsync(); throw; }
        }
        return await db.Boards.Where(b => b.Id == column.BoardId).Select(b => (int?)b.ProjectId).FirstOrDefaultAsync();
    }

    public async Task<(int? ProjectId, bool Found, bool HasTasks)> DeleteColumnAsync(int id)
    { var c = await db.BoardColumns.Include(c => c.Tasks).Include(c => c.Board).ThenInclude(b => b.Project).FirstOrDefaultAsync(c => c.Id == id); if (c is null || c.IsArchived || c.Board.IsArchived || c.Board.Project.IsArchived) return (null, false, false); if (c.Tasks.Count > 0) return (c.Board.ProjectId, true, true); var pid = c.Board.ProjectId; db.BoardColumns.Remove(c); await db.SaveChangesAsync(); return (pid, true, false); }

    public async Task<int?> ToggleColumnAsync(int id)
    { var c = await db.BoardColumns.Include(c => c.Board).ThenInclude(b => b.Project).FirstOrDefaultAsync(c => c.Id == id); if (c is null || c.Board.IsArchived || c.Board.Project.IsArchived) return null; c.IsArchived = !c.IsArchived; c.ArchivedAt = c.IsArchived ? DateTime.UtcNow : null; await db.SaveChangesAsync(); return c.Board.ProjectId; }

    public async Task<int?> ToggleBoardAsync(int id)
    { var b = await db.Boards.Include(b => b.Project).FirstOrDefaultAsync(b => b.Id == id); if (b is null || b.Project.IsArchived) return null; b.IsArchived = !b.IsArchived; b.ArchivedAt = b.IsArchived ? DateTime.UtcNow : null; await db.SaveChangesAsync(); return b.ProjectId; }

    public async Task<(int? ProjectId, bool Found, bool HasTasks)> DeleteBoardAsync(int id)
    { var b = await db.Boards.Include(b => b.Project).Include(b => b.Columns).ThenInclude(c => c.Tasks).FirstOrDefaultAsync(b => b.Id == id); if (b is null || b.IsArchived || b.Project.IsArchived) return (null, false, false); if (b.Columns.Any(c => c.Tasks.Count > 0)) return (b.ProjectId, true, true); var projectId = b.ProjectId; db.Boards.Remove(b); await db.SaveChangesAsync(); return (projectId, true, false); }

    public async Task<bool> MoveTaskAsync(int taskId, int columnId, int destinationPosition)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var task = await db.Tasks.Include(t => t.projects).Include(t => t.BoardColumn).ThenInclude(c => c.Board)
            .FirstOrDefaultAsync(t => t.Id == taskId);
        var column = await db.BoardColumns.Include(c => c.Board).ThenInclude(b => b.Project)
            .FirstOrDefaultAsync(c => c.Id == columnId);
        if (task is null || task.IsArchived || task.projects.IsArchived || task.BoardColumn.IsArchived ||
            task.BoardColumn.Board.IsArchived || column is null || column.IsArchived || column.Board.IsArchived ||
            column.Board.Project.IsArchived || column.Board.ProjectId != task.ProjectId) return false;
        var sourceColumnId = task.BoardColumnId;
        var sourceTasks = await ActiveTasksInColumn(sourceColumnId, task.Id);
        if (sourceColumnId == column.Id)
        {
            sourceTasks.Insert(Math.Clamp(destinationPosition, 0, sourceTasks.Count), task);
            SetPositions(sourceTasks);
        }
        else
        {
            SetPositions(sourceTasks);
            var destinationTasks = await ActiveTasksInColumn(column.Id, task.Id);
            task.BoardColumnId = column.Id;
            destinationTasks.Insert(Math.Clamp(destinationPosition, 0, destinationTasks.Count), task);
            SetPositions(destinationTasks);
        }
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return true;
    }

    private async Task<List<AllTask>> ActiveTasksInColumn(int columnId, int excludeTaskId) => await db.Tasks
        .Where(t => t.BoardColumnId == columnId && t.Id != excludeTaskId && !t.IsArchived &&
            !t.projects.IsArchived && !t.BoardColumn.IsArchived && !t.BoardColumn.Board.IsArchived)
        .OrderBy(t => t.Position).ThenBy(t => t.Id).ToListAsync();

    private static void SetPositions(IReadOnlyList<AllTask> tasks)
    { for (var index = 0; index < tasks.Count; index++) tasks[index].Position = index; }
}

public sealed record KanbanPageData(IReadOnlyList<Models.Project> Projects, Models.Project? Project, Board? Board);
