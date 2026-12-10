using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Models.ViewModels;

namespace TaskFlow_Project_Managment_System.Services;

public sealed class GanttBL(TaskBL taskBL, WorkspaceAccessService workspaceAccess)
{
    public async Task<GanttViewModel?> GetProjectTimelineAsync(int projectId, CancellationToken cancellationToken)
    {
        if (await workspaceAccess.GetSelectedWorkspaceIdAsync() is not int workspaceId) return null;

        var project = await taskBL.ActiveProjects(workspaceId).AsNoTracking()
            .Where(project => project.Id == projectId)
            .Select(project => new { project.Id, project.Name })
            .SingleOrDefaultAsync(cancellationToken);
        if (project is null) return null;

        var tasks = await taskBL.ActiveTasks(workspaceId).AsNoTracking()
            .Where(task => task.ProjectId == project.Id)
            .OrderBy(task => task.DueDate == null)
            .ThenBy(task => task.DueDate)
            .ThenBy(task => task.Title)
            .ThenBy(task => task.Id)
            .Select(task => new GanttTaskViewModel(task.Id, task.Title, task.BoardColumn.Board.Title,
                task.BoardColumn.Title, task.BoardColumn.Status, task.DueDate))
            .ToListAsync(cancellationToken);

        return new GanttViewModel(project.Id, project.Name, tasks);
    }
}
