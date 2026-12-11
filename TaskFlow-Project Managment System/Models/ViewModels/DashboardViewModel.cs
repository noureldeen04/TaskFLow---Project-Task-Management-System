namespace TaskFlow_Project_Managment_System.Models.ViewModels;

using TaskState = Enums.TaskStatus.Taskstatus;

public sealed record DashboardViewModel(
    int WorkspaceId,
    string WorkspaceName,
    int UserId,
    DashboardOverviewViewModel Overview,
    DashboardStatusByProjectViewModel StatusByProject,
    IReadOnlyList<DashboardProjectProgressViewModel> Projects,
    IReadOnlyList<DashboardWorkloadViewModel> Workload,
    DashboardOverdueViewModel Overdue);

public sealed record DashboardOverviewViewModel(
    int TotalTasks, int CompletedTasks, int InProgressTasks, int OverdueTasks, int ActiveProjects);

public sealed record DashboardTaskStatusViewModel(TaskState Status, string Name, int Count, decimal Percentage);

/// <summary>
/// "Tasks by status" for one project. Admin and the workspace Owner pick from every active project and see all
/// its tasks; Users pick from projects with tasks assigned to them and see only those tasks (OnlyMine).
/// </summary>
public sealed record DashboardStatusByProjectViewModel(
    IReadOnlyList<DashboardProjectOptionViewModel> Projects,
    int? SelectedProjectId,
    IReadOnlyList<DashboardTaskStatusViewModel> Statuses,
    int TotalTasks,
    bool OnlyMine);

public sealed record DashboardProjectOptionViewModel(int Id, string Name);

public sealed record DashboardProjectProgressViewModel(
    int Id, string Name, int CompletedTasks, int TotalTasks, decimal Percentage);

public sealed record DashboardWorkloadViewModel(string Name, int OpenAssignments, int CompletedAssignments);

public sealed record DashboardOverdueViewModel(
    IReadOnlyList<DashboardOverdueTaskViewModel> Tasks, int Page, int PageCount, string TimeZoneName);

public sealed record DashboardOverdueTaskViewModel(
    int Id, string Title, string ProjectName, DateTime DueDate, IReadOnlyList<string> Assignees);
