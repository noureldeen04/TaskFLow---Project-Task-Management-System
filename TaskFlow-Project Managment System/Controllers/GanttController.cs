using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow_Project_Managment_System.Controllers;

[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class GanttController(GanttBL gantt, ProjectBL projects, WorkspaceAccessService workspaceAccess) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(int? id, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid || id is <= 0) return NotFound();
        if (await workspaceAccess.GetCurrentUserIdAsync() is null) return Challenge();
        if (id is null)
        {
            if (await workspaceAccess.GetSelectedWorkspaceIdAsync() is null)
                return RedirectToAction("Index", "WorkSpace");

            return View("Projects", await projects.GetProjectsAsync(archived: false));
        }

        var page = await gantt.GetProjectTimelineAsync(id.Value, cancellationToken);
        return page is null ? NotFound() : View(page);
    }
}
