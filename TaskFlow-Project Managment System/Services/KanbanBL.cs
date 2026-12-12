using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Models.Enums;
using WorkflowStatus = TaskFlow_Project_Managment_System.Models.Enums.TaskStatus;
using Microsoft.AspNetCore.SignalR;
using TaskFlow_Project_Managment_System.Hubs;

namespace TaskFlow_Project_Managment_System.Services;

public sealed class KanbanBL(
    WorkFlowContext db,
    WorkspaceAccessService workspaceAccess,
    ActivityLogService activityLog,
    NotificationService notificationService,
    IHubContext<NotificationHub> hub)
{
    private IQueryable<Models.Project> ActiveProjects(int? workspaceId) =>
        db.Projects.Where(project =>
            workspaceId.HasValue && project.WorkspaceId == workspaceId && !project.IsArchived);

    private IQueryable<Board> WorkspaceBoards(int? workspaceId, int? projectId = null) =>
        db.Boards.Where(board => workspaceId.HasValue &&
            board.Project.WorkspaceId == workspaceId && !board.Project.IsArchived &&
            (!projectId.HasValue || board.ProjectId == projectId));

    private IQueryable<BoardColumn> WorkspaceColumns(int? workspaceId, int? projectId = null, int? boardId = null) =>
        db.BoardColumns.Where(column => workspaceId.HasValue &&
            column.Board.Project.WorkspaceId == workspaceId && !column.Board.Project.IsArchived &&
            (!projectId.HasValue || column.Board.ProjectId == projectId) &&
            (!boardId.HasValue || column.BoardId == boardId));

    private IQueryable<AllTask> ActiveTasks(int? workspaceId) =>
        db.Tasks.Where(task => workspaceId.HasValue && task.projects.WorkspaceId == workspaceId &&
            task.BoardColumn.Board.ProjectId == task.ProjectId && !task.IsArchived &&
            !task.projects.IsArchived && !task.BoardColumn.IsArchived && !task.BoardColumn.Board.IsArchived);

    public async Task<KanbanPageData?> GetBoardAsync(int? projectId, int? boardId)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        if (workspaceId is null) return null;

        if (boardId is int requestedBoardId)
        {
            projectId = await WorkspaceBoards(workspaceId, projectId).AsNoTracking()
                .Where(board => board.Id == requestedBoardId && !board.IsArchived)
                .Select(board => (int?)board.ProjectId)
                .SingleOrDefaultAsync();
            if (projectId is null) return null;
        }

        var projectsQuery = ActiveProjects(workspaceId).AsNoTracking();
        Models.Project? project = null;
        if (projectId is int selectedProjectId)
        {
            project = await projectsQuery.Include(p => p.Boards).Include(p => p.Labels)
                .Include(p => p.CustomFields).AsSplitQuery().SingleOrDefaultAsync(p => p.Id == selectedProjectId);
            if (project is null) return null;
        }

        var projects = await projectsQuery.OrderBy(p => p.Name).ToListAsync();
        var board = project?.Boards.FirstOrDefault(b => !b.IsArchived && (!boardId.HasValue || b.Id == boardId));
        if (board is null) return boardId.HasValue ? null : new(projects, project, null);

        board.Columns = await WorkspaceColumns(workspaceId, projectId, board.Id).AsNoTracking()
            .Where(c => !c.Board.IsArchived).ToListAsync();
        var tasks = await ActiveTasks(workspaceId).AsNoTracking()
            .Where(t => t.ProjectId == projectId && t.BoardColumn.BoardId == board.Id)
            .Include(t => t.TaskAssignees.Where(a => a.User.WorkspaceId == workspaceId ||
                a.User.OwnedWorkspaces.Any(w => w.Id == workspaceId))).ThenInclude(a => a.User)
            .Include(t => t.TaskLabels.Where(l => l.labels.ProjectId == l.tasks.ProjectId)).ThenInclude(l => l.labels)
            .OrderBy(t => t.Position).ThenBy(t => t.Id).ToListAsync();
        var tasksByColumn = tasks.ToLookup(t => t.BoardColumnId);
        foreach (var column in board.Columns)
            column.Tasks = tasksByColumn[column.Id].ToList();

        return new(projects, project, board);
    }

    public async Task<int?> CreateBoardAsync(int projectId, string title, string? description)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        if (!await ActiveProjects(workspaceId).AnyAsync(p => p.Id == projectId) ||
            string.IsNullOrWhiteSpace(title) || title.Trim().Length > 150 || description?.Length > 500) return null;

        var board = new Board
        {
            ProjectId = projectId,
            Title = title.Trim(),
            Description = description,
            CreatedAt = DateTime.UtcNow
        };

        await using var transaction = await db.Database.BeginTransactionAsync();

        db.Boards.Add(board);
        await db.SaveChangesAsync();

        await activityLog.QueueAsync(
            workspaceId,
            ActivityEntityType.Board,
            board.Id,
            ActivityActionType.Created,
            $"Board '{board.Title}' was created.");

        var columns = new List<BoardColumn>
        {
            new BoardColumn
            {
                BoardId = board.Id,
                Title = "To Do",
                Order = 0,
                Status = WorkflowStatus.Taskstatus.ToDo
            },
            new BoardColumn
            {
                BoardId = board.Id,
                Title = "In Progress",
                Order = 1,
                Status = WorkflowStatus.Taskstatus.InProgress
            },
            new BoardColumn
            {
                BoardId = board.Id,
                Title = "Done",
                Order = 2,
                Status = WorkflowStatus.Taskstatus.Done
            }
        };

        db.BoardColumns.AddRange(columns);
        await db.SaveChangesAsync();

        foreach (var column in columns)
        {
            await activityLog.QueueAsync(
                workspaceId,
                ActivityEntityType.BoardColumn,
                column.Id,
                ActivityActionType.Created,
                $"Column '{column.Title}' was created in board '{board.Title}'.");
        }

        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        return board.Id;
    }

    public async Task<int?> CreateColumnAsync(int boardId, string title, int status, int? projectId)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var board = await WorkspaceBoards(workspaceId, projectId).FirstOrDefaultAsync(b => b.Id == boardId && !b.IsArchived);
        if (board is null || string.IsNullOrWhiteSpace(title) || title.Trim().Length > 100 || !Enum.IsDefined(typeof(WorkflowStatus.Taskstatus), status)) return null;
        var order = (await WorkspaceColumns(workspaceId, board.ProjectId, board.Id).Select(c => (int?)c.Order).MaxAsync() ?? -1) + 1;
        var column = new BoardColumn { BoardId = boardId, Title = title.Trim(), Order = order, Status = (WorkflowStatus.Taskstatus)status };

        await using var transaction = await db.Database.BeginTransactionAsync();

        db.BoardColumns.Add(column);
        await db.SaveChangesAsync();

        await activityLog.QueueAsync(
            workspaceId,
            ActivityEntityType.BoardColumn,
            column.Id,
            ActivityActionType.Created,
            $"Column '{column.Title}' was created.");

        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return board.ProjectId;
    }

    public async Task<int?> UpdateBoardAsync(int boardId, string title, string? description, int? projectId)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var board = await WorkspaceBoards(workspaceId, projectId).FirstOrDefaultAsync(b => b.Id == boardId && !b.IsArchived);
        if (board is null || string.IsNullOrWhiteSpace(title) || title.Trim().Length > 150 || description?.Length > 500) return null;
        board.Title = title.Trim();
        board.Description = description;

        await activityLog.QueueAsync(
            workspaceId,
            ActivityEntityType.Board,
            board.Id,
            ActivityActionType.Updated,
            $"Board '{board.Title}' was updated.");

        await db.SaveChangesAsync();
        return board.ProjectId;
    }

    public async Task<bool> CreateLabelAsync(int projectId, string name, string color)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        if (!await ActiveProjects(workspaceId).AnyAsync(p => p.Id == projectId) ||
            string.IsNullOrWhiteSpace(name) ||
            name.Trim().Length > 50 ||
            string.IsNullOrWhiteSpace(color) ||
            !System.Text.RegularExpressions.Regex.IsMatch(color, "^#[0-9a-fA-F]{6}$") ||
            await db.Labels.AnyAsync(l => l.ProjectId == projectId && l.Name == name.Trim()))
        {
            return false;
        }

        var label = new Label
        {
            ProjectId = projectId,
            Name = name.Trim(),
            Color = color
        };

        await using var transaction = await db.Database.BeginTransactionAsync();

        db.Labels.Add(label);
        await db.SaveChangesAsync();

        await activityLog.QueueAsync(
            workspaceId,
            ActivityEntityType.Label,
            label.Id,
            ActivityActionType.Created,
            $"Label '{label.Name}' was created.");

        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return true;
    }

    public async Task<bool> DeleteLabelAsync(int projectId, int id)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var definition = await db.Labels.Include(item => item.TaskLabels)
            .SingleOrDefaultAsync(item => item.Id == id && item.ProjectId == projectId &&
                item.Project.WorkspaceId == workspaceId && !item.Project.IsArchived);
        if (definition is null) return false;

        db.TaskLabels.RemoveRange(definition.TaskLabels);
        db.Labels.Remove(definition);
        await db.SaveChangesAsync();
        return true;
    }

    public async Task<bool> DeleteCustomFieldAsync(int projectId, int id)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var definition = await db.CustomFields.Include(item => item.TaskCustomFieldValues)
            .SingleOrDefaultAsync(item => item.Id == id && item.ProjectId == projectId &&
                item.Project.WorkspaceId == workspaceId && !item.Project.IsArchived);
        if (definition is null) return false;

        db.TaskCustomFieldValues.RemoveRange(definition.TaskCustomFieldValues);
        db.CustomFields.Remove(definition);
        await db.SaveChangesAsync();
        return true;
    }

    public async Task<bool> CreateCustomFieldAsync(int projectId, string name, int type, bool required)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        if (!await ActiveProjects(workspaceId).AnyAsync(p => p.Id == projectId) ||
            string.IsNullOrWhiteSpace(name) ||
            name.Trim().Length > 100 ||
            !Enum.IsDefined(typeof(CustomFieldType), type) ||
            await db.CustomFields.AnyAsync(f => f.ProjectId == projectId && f.Name == name.Trim()))
        {
            return false;
        }

        var customField = new CustomField
        {
            ProjectId = projectId,
            Name = name.Trim(),
            DataType = (CustomFieldType)type,
            IsRequired = required
        };

        await using var transaction = await db.Database.BeginTransactionAsync();

        db.CustomFields.Add(customField);
        await db.SaveChangesAsync();

        await activityLog.QueueAsync(
            workspaceId,
            ActivityEntityType.CustomField,
            customField.Id,
            ActivityActionType.Created,
            $"Custom field '{customField.Name}' was created.");

        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return true;
    }

    public async Task<int?> UpdateColumnAsync(int columnId, string title, int? status, int? boardId, int? projectId)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var column = await WorkspaceColumns(workspaceId, projectId, boardId).Include(c => c.Board)
            .FirstOrDefaultAsync(c => c.Id == columnId && !c.IsArchived && !c.Board.IsArchived);
        if (column is null || string.IsNullOrWhiteSpace(title) || title.Trim().Length > 100 ||
            (status.HasValue && !Enum.IsDefined(typeof(WorkflowStatus.Taskstatus), status.Value))) return null;
        column.Title = title.Trim();
        if (status.HasValue) column.Status = (WorkflowStatus.Taskstatus)status.Value;

        await activityLog.QueueAsync(
            workspaceId,
            ActivityEntityType.BoardColumn,
            column.Id,
            ActivityActionType.Updated,
            $"Column '{column.Title}' was updated.");

        await db.SaveChangesAsync();
        return column.Board.ProjectId;
    }

    public async Task<int?> ReorderColumnAsync(int columnId, int direction, int? boardId, int? projectId)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        if (workspaceId is null || direction is not (-1 or 1)) return null;

        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var column = await WorkspaceColumns(workspaceId, projectId, boardId).Include(c => c.Board)
            .FirstOrDefaultAsync(c => c.Id == columnId && !c.IsArchived && !c.Board.IsArchived);
        if (column is null) return null;

        var siblings = WorkspaceColumns(workspaceId, column.Board.ProjectId, column.BoardId);
        var neighbors = direction < 0
            ? siblings.Where(c => c.Order < column.Order).OrderByDescending(c => c.Order)
            : siblings.Where(c => c.Order > column.Order).OrderBy(c => c.Order);
        var other = await neighbors.FirstOrDefaultAsync();
        if (other is not null)
        {
            // Use a spare order to avoid violating the unique board/order index while swapping.
            var oldOrder = column.Order;
            var newOrder = other.Order;
            column.Order = await siblings.MaxAsync(c => c.Order) + 1;
            await db.SaveChangesAsync();
            other.Order = oldOrder;
            await db.SaveChangesAsync();
            column.Order = newOrder;
            await db.SaveChangesAsync();

            await activityLog.QueueAsync(
                workspaceId,
                ActivityEntityType.BoardColumn,
                column.Id,
                ActivityActionType.Moved,
                $"Column '{column.Title}' was reordered.");

            await db.SaveChangesAsync();
        }
        await transaction.CommitAsync();
        return column.Board.ProjectId;
    }

    public async Task<(int? ProjectId, bool Found, bool HasTasks)> DeleteColumnAsync(int id, int? boardId, int? projectId)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var column = await WorkspaceColumns(workspaceId, projectId, boardId).Include(c => c.Board)
            .FirstOrDefaultAsync(c => c.Id == id && !c.IsArchived && !c.Board.IsArchived);
        if (column is null) return (null, false, false);
        if (await db.Tasks.AnyAsync(task => task.BoardColumnId == column.Id))
            return (column.Board.ProjectId, true, true);

        db.BoardColumns.Remove(column);

        await activityLog.QueueAsync(
            workspaceId,
            ActivityEntityType.BoardColumn,
            column.Id,
            ActivityActionType.Deleted,
            $"Column '{column.Title}' was deleted.");

        await db.SaveChangesAsync();
        return (column.Board.ProjectId, true, false);
    }

    public async Task<int?> ToggleColumnAsync(int id, int? boardId, int? projectId)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var column = await WorkspaceColumns(workspaceId, projectId, boardId).Include(c => c.Board)
            .FirstOrDefaultAsync(c => c.Id == id && !c.Board.IsArchived);
        if (column is null) return null;

        column.IsArchived = !column.IsArchived;
        column.ArchivedAt = column.IsArchived ? DateTime.UtcNow : null;

        await activityLog.QueueAsync(
            workspaceId,
            ActivityEntityType.BoardColumn,
            column.Id,
            column.IsArchived ? ActivityActionType.Archived : ActivityActionType.Restored,
            column.IsArchived
                ? $"Column '{column.Title}' was archived."
                : $"Column '{column.Title}' was restored.");

        await db.SaveChangesAsync();
        return column.Board.ProjectId;
    }

    public async Task<int?> ToggleBoardAsync(int id, int? projectId)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var board = await WorkspaceBoards(workspaceId, projectId).FirstOrDefaultAsync(b => b.Id == id);
        if (board is null) return null;

        board.IsArchived = !board.IsArchived;
        board.ArchivedAt = board.IsArchived ? DateTime.UtcNow : null;

        await activityLog.QueueAsync(
            workspaceId,
            ActivityEntityType.Board,
            board.Id,
            board.IsArchived ? ActivityActionType.Archived : ActivityActionType.Restored,
            board.IsArchived
                ? $"Board '{board.Title}' was archived."
                : $"Board '{board.Title}' was restored.");

        await db.SaveChangesAsync();
        return board.ProjectId;
    }

    public async Task<(int? ProjectId, bool Found, bool HasTasks)> DeleteBoardAsync(int id, int? projectId)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var board = await WorkspaceBoards(workspaceId, projectId).FirstOrDefaultAsync(b => b.Id == id && !b.IsArchived);
        if (board is null) return (null, false, false);
        if (await db.Tasks.AnyAsync(task => task.BoardColumn.BoardId == board.Id))
            return (board.ProjectId, true, true);

        db.Boards.Remove(board);

        await activityLog.QueueAsync(
            workspaceId,
            ActivityEntityType.Board,
            board.Id,
            ActivityActionType.Deleted,
            $"Board '{board.Title}' was deleted.");

        await db.SaveChangesAsync();
        return (board.ProjectId, true, false);
    }

    public async Task<bool> MoveTaskAsync(int taskId, int columnId, int destinationPosition,
        int? projectId, int boardId, int sourceColumnId)
    {
        if (boardId <= 0 || sourceColumnId <= 0) return false;
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        if (workspaceId is null) return false;

        var actorUserId = await workspaceAccess.GetCurrentUserIdAsync();

        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var activeTasks = ActiveTasks(workspaceId);
        var task = await activeTasks
           .Include(t => t.BoardColumn)
           .Include(t => t.TaskAssignees)
           .FirstOrDefaultAsync(t => t.Id == taskId &&
              (!projectId.HasValue || t.ProjectId == projectId) &&
              t.BoardColumn.BoardId == boardId &&
              t.BoardColumnId == sourceColumnId);
        if (task is null) return false;

        var column = await WorkspaceColumns(workspaceId, task.ProjectId, boardId)
            .FirstOrDefaultAsync(c => c.Id == columnId && !c.IsArchived && !c.Board.IsArchived);
        if (column is null) return false;

        var originalColumnId = task.BoardColumnId;
        var originalColumnTitle = task.BoardColumn.Title;
        var originalStatus = task.BoardColumn.Status;
        var projectTasks = activeTasks.Where(t => t.ProjectId == task.ProjectId && t.Id != task.Id);
        var sourceTasks = await TasksInColumnAsync(projectTasks, originalColumnId);
        if (originalColumnId == column.Id)
        {
            sourceTasks.Insert(Math.Clamp(destinationPosition, 0, sourceTasks.Count), task);
            SetPositions(sourceTasks);
        }
        else
        {
            var destinationTasks = await TasksInColumnAsync(projectTasks, column.Id);
            SetPositions(sourceTasks);
            task.BoardColumnId = column.Id;
            destinationTasks.Insert(Math.Clamp(destinationPosition, 0, destinationTasks.Count), task);
            SetPositions(destinationTasks);
        }

        var actionType = originalColumnId != column.Id && originalStatus != column.Status
            ? ActivityActionType.StatusChanged
            : ActivityActionType.Moved;
        var description = actionType == ActivityActionType.StatusChanged
            ? $"Task '{task.Title}' moved from '{originalColumnTitle}' to '{column.Title}'."
            : $"Task '{task.Title}' moved to column '{column.Title}'.";

        await activityLog.QueueAsync(
          workspaceId,
          ActivityEntityType.Task,
          task.Id,
          actionType,
          description);

        var notificationsToSend = new List<Notification>();

        if (originalColumnId != column.Id)
        {
            var recipients = task.TaskAssignees
                .Select(a => a.UserId)
                .Where(userId => userId != actorUserId)
                .Distinct()
                .ToList();

            var title = actionType == ActivityActionType.StatusChanged
                ? "Task status changed"
                : "Task moved";

            var type = actionType == ActivityActionType.StatusChanged
                ? "TaskStatusChanged"
                : "TaskMoved";

            foreach (var userId in recipients)
            {
                notificationsToSend.Add(notificationService.Create(
                    userId,
                    workspaceId,
                    title,
                    description,
                    type,
                    $"/Task/Details/{task.Id}"));
            }
        }

        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        foreach (var notification in notificationsToSend)
        {
            await notificationService.SendToUserAsync(notification);
        }
        try
        {
            await hub.Clients.Group(NotificationHub.BoardGroup(boardId))
                .SendAsync("BoardTaskChanged", new { boardId = boardId, taskId = task.Id });
        }
        catch
        {
        }

        return true;
    }

    private static Task<List<AllTask>> TasksInColumnAsync(IQueryable<AllTask> projectTasks, int columnId) =>
        projectTasks.Where(t => t.BoardColumnId == columnId)
            .OrderBy(t => t.Position).ThenBy(t => t.Id).ToListAsync();

    private static void SetPositions(IReadOnlyList<AllTask> tasks)
    {
        for (var index = 0; index < tasks.Count; index++) tasks[index].Position = index;
    }
}

public sealed record KanbanPageData(IReadOnlyList<Models.Project> Projects, Models.Project? Project, Board? Board);