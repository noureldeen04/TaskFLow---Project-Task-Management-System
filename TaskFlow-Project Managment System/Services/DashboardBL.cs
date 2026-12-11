using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Models.ViewModels;
using TaskState = TaskFlow_Project_Managment_System.Models.Enums.TaskStatus.Taskstatus;

namespace TaskFlow_Project_Managment_System.Services;

public sealed class DashboardBL(TaskBL taskBL, WorkspaceAccessService workspaceAccess)
{
    private const int OverduePageSize = 10;

    public async Task<DashboardViewModel?> GetAsync(
        int workspaceId, int userId, int overduePage, int? statusProjectId, CancellationToken cancellationToken)
    {
        var workspaceName = await (await workspaceAccess.QueryAccessibleWorkspacesAsync())
            .AsNoTracking()
            .Where(workspace => workspace.Id == workspaceId)
            .Select(workspace => workspace.Name)
            .SingleOrDefaultAsync(cancellationToken);
        if (workspaceName is null) return null;

        // DueDate is a wall time from the task form's datetime-local field.
        var now = DateTime.SpecifyKind(DateTime.Now, DateTimeKind.Unspecified);
        var activeTasks = taskBL.ActiveTasks(workspaceId).AsNoTracking();
        var overdueTasks = activeTasks.Where(task => task.BoardColumn.Status != TaskState.Done && task.DueDate < now);

        var taskCounts = await activeTasks
            .GroupBy(task => new { task.ProjectId, task.BoardColumn.Status })
            .Select(group => new { group.Key.ProjectId, group.Key.Status, Count = group.Count() })
            .ToListAsync(cancellationToken);
        var statusCounts = taskCounts.GroupBy(row => row.Status)
            .ToDictionary(group => group.Key, group => group.Sum(row => row.Count));
        var totalTasks = taskCounts.Sum(row => row.Count);
        var statusByProject = await GetStatusByProjectAsync(activeTasks, workspaceId, userId, statusProjectId, cancellationToken);

        var activeProjects = await taskBL.ActiveProjects(workspaceId).AsNoTracking()
            .OrderBy(project => project.Name).ThenBy(project => project.Id)
            .Select(project => new { project.Id, project.Name })
            .ToListAsync(cancellationToken);
        var countsByProject = taskCounts.ToLookup(row => row.ProjectId);
        var projects = activeProjects.Select(project =>
        {
            var counts = countsByProject[project.Id];
            var total = counts.Sum(row => row.Count);
            var completed = counts.FirstOrDefault(row => row.Status == TaskState.Done)?.Count ?? 0;
            return new DashboardProjectProgressViewModel(project.Id, project.Name, completed, total, Percentage(completed, total));
        }).ToList();

        var eligibleUsers = taskBL.EligibleUsers(workspaceId).AsNoTracking();
        var eligibleUserIds = eligibleUsers.Select(user => user.Id);
        var assignmentCounts = await activeTasks
            .SelectMany(task => task.TaskAssignees.Where(assignment => eligibleUserIds.Contains(assignment.UserId)),
                (task, assignment) => new { assignment.UserId, task.BoardColumn.Status })
            .GroupBy(assignment => new { assignment.UserId, assignment.Status })
            .Select(group => new { group.Key.UserId, group.Key.Status, Count = group.Count() })
            .ToListAsync(cancellationToken);
        var countsByMember = assignmentCounts.ToLookup(row => row.UserId);
        var members = await eligibleUsers.OrderBy(user => user.FullName).ThenBy(user => user.Id)
            .Select(user => new { user.Id, user.FullName }).ToListAsync(cancellationToken);
        var workload = members.Select(member =>
        {
            var counts = countsByMember[member.Id];
            var completed = counts.FirstOrDefault(row => row.Status == TaskState.Done)?.Count ?? 0;
            return new DashboardWorkloadViewModel(member.FullName, counts.Sum(row => row.Count) - completed, completed);
        }).OrderByDescending(member => member.OpenAssignments)
          .ThenByDescending(member => member.CompletedAssignments)
          .ToList();

        var overdueCount = await overdueTasks.CountAsync(cancellationToken);
        var pageCount = (int)Math.Ceiling(overdueCount / (decimal)OverduePageSize);
        var page = Math.Clamp(overduePage, 1, Math.Max(1, pageCount));
        var overdueRows = overdueCount == 0 ? [] : await overdueTasks
            .OrderBy(task => task.DueDate).ThenBy(task => task.Id)
            .Skip((page - 1) * OverduePageSize).Take(OverduePageSize)
            .Select(task => new DashboardOverdueTaskViewModel(task.Id, task.Title, task.projects.Name, task.DueDate!.Value,
                task.TaskAssignees.Where(assignment => eligibleUserIds.Contains(assignment.UserId))
                    .OrderBy(assignment => assignment.User.FullName).ThenBy(assignment => assignment.UserId)
                    .Select(assignment => assignment.User.FullName).ToList()))
            .ToListAsync(cancellationToken);

        var overview = new DashboardOverviewViewModel(totalTasks, statusCounts.GetValueOrDefault(TaskState.Done),
            statusCounts.GetValueOrDefault(TaskState.InProgress), overdueCount, projects.Count);
        var overdue = new DashboardOverdueViewModel(overdueRows, page, pageCount, TimeZoneInfo.Local.Id);
        return new DashboardViewModel(workspaceId, workspaceName, userId, overview, statusByProject, projects, workload, overdue);
    }

    // "Tasks by status" for one project. Admin and the workspace Owner choose from every active project and see all
    // of its tasks; Users choose from projects where they have assigned tasks and see only their own tasks.
    // An unknown or unavailable project falls back to the first option (projects are ordered by name).
    private async Task<DashboardStatusByProjectViewModel> GetStatusByProjectAsync(IQueryable<AllTask> activeTasks,
        int workspaceId, int userId, int? requestedProjectId, CancellationToken cancellationToken)
    {
        var onlyMine = !await workspaceAccess.CanManageSelectedWorkspaceAsync();
        var tasks = onlyMine
            ? activeTasks.Where(task => task.TaskAssignees.Any(assignment => assignment.UserId == userId))
            : activeTasks;
        var projects = taskBL.ActiveProjects(workspaceId).AsNoTracking();
        if (onlyMine) projects = projects.Where(project => tasks.Any(task => task.ProjectId == project.Id));

        var options = await projects.OrderBy(project => project.Name).ThenBy(project => project.Id)
            .Select(project => new DashboardProjectOptionViewModel(project.Id, project.Name))
            .ToListAsync(cancellationToken);
        var selected = options.FirstOrDefault(option => option.Id == requestedProjectId) ?? options.FirstOrDefault();

        var counts = selected is null
            ? new Dictionary<TaskState, int>()
            : await tasks.Where(task => task.ProjectId == selected.Id)
                .GroupBy(task => task.BoardColumn.Status)
                .Select(group => new { Status = group.Key, Count = group.Count() })
                .ToDictionaryAsync(row => row.Status, row => row.Count, cancellationToken);
        var total = counts.Values.Sum();
        var statuses = Enum.GetValues<TaskState>().Union(counts.Keys)
            .Select(status => new DashboardTaskStatusViewModel(status, StatusName(status),
                counts.GetValueOrDefault(status), Percentage(counts.GetValueOrDefault(status), total)))
            .ToList();
        return new DashboardStatusByProjectViewModel(options, selected?.Id, statuses, total, onlyMine);
    }

    private static decimal Percentage(int count, int total) => total == 0 ? 0 : 100m * count / total;

    private static string StatusName(TaskState status) => status switch
    {
        TaskState.ToDo => "To do",
        TaskState.InProgress => "In progress",
        TaskState.Review => "Review",
        TaskState.Done => "Done",
        _ => status.ToString()
    };
}
