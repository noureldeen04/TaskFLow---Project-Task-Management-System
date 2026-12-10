using TaskState = TaskFlow_Project_Managment_System.Models.Enums.TaskStatus.Taskstatus;

namespace TaskFlow_Project_Managment_System.Models.ViewModels;

public sealed record GanttViewModel(
    int ProjectId,
    string ProjectName,
    IReadOnlyList<GanttTaskViewModel> Tasks);

public sealed record GanttTaskViewModel(
    int Id,
    string Title,
    string Board,
    string Column,
    TaskState Status,
    DateTime? DueDate);
