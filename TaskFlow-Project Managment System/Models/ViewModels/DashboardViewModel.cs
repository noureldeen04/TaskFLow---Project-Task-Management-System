namespace TaskFlow_Project_Managment_System.Models.ViewModels;

using TaskState = Enums.TaskStatus.Taskstatus;

public sealed record DashboardViewModel(
    int WorkspaceId,
    string WorkspaceName,
    int UserId,
    DashboardOverviewViewModel Overview,
    IReadOnlyList<DashboardTaskStatusViewModel> TaskStatuses,
    IReadOnlyList<DashboardProjectProgressViewModel> Projects,
    IReadOnlyList<DashboardWorkloadViewModel> Workload,
    DashboardOverdueViewModel Overdue);

public sealed record DashboardOverviewViewModel(
    int TotalTasks, int CompletedTasks, int InProgressTasks, int OverdueTasks, int ActiveProjects);

public sealed record DashboardTaskStatusViewModel(TaskState Status, string Name, int Count, decimal Percentage);

public sealed record DashboardProjectProgressViewModel(
    int Id, string Name, int CompletedTasks, int TotalTasks, decimal Percentage);

public sealed record DashboardWorkloadViewModel(string Name, int OpenAssignments, int CompletedAssignments);

public sealed record DashboardOverdueViewModel(
    IReadOnlyList<DashboardOverdueTaskViewModel> Tasks, int Page, int PageCount, string TimeZoneName);

public sealed record DashboardOverdueTaskViewModel(
    int Id, string Title, string ProjectName, DateTime DueDate, IReadOnlyList<string> Assignees);
