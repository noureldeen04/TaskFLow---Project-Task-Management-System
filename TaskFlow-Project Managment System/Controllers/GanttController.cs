using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow_Project_Managment_System.Controllers;

[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class GanttController(GanttBL gantt, ProjectBL projects, ProjectSelectionService projectSelection,
    WorkspaceAccessService workspaceAccess) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(int? id, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid || id is <= 0) return NotFound();
        if (await workspaceAccess.GetCurrentUserIdAsync() is null) return Challenge();
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        if (id is null && workspaceId is null)
            return RedirectToAction("Index", "WorkSpace");

        var availableProjects = workspaceId is int selectedWorkspaceId
            ? await projects.GetProjectsAsync(archived: false, selectedWorkspaceId)
            : [];
        var availableProjectIds = availableProjects.Select(project => project.Id).ToArray();
        var requestedIdIsSelectable = id is int requestedProjectId && availableProjectIds.Contains(requestedProjectId);
        if (id is int && !requestedIdIsSelectable)
            Response.Cookies.Delete("SelectedProject", new CookieOptions { Path = "/" });
        if (id is null && workspaceId is int currentWorkspaceId)
            id = await projectSelection.GetSelectedProjectIdAsync(currentWorkspaceId, availableProjectIds);
        if (id is null)
        {
            ViewBag.Projects = availableProjects;
            return View("Projects", availableProjects);
        }

        if (workspaceId is int activeWorkspaceId &&
            (requestedIdIsSelectable || availableProjectIds.Contains(id.Value)))
            await projectSelection.SelectAsync(activeWorkspaceId, id.Value, availableProjectIds);

        var page = await gantt.GetProjectTimelineAsync(id.Value, cancellationToken);
        if (page is null) return NotFound();
        ViewBag.Projects = availableProjects;
        ViewBag.ProjectId = page.ProjectId;
        return View(page);
    }
}
