using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow_Project_Managment_System.Controllers;

[Authorize]
public class TasksController(TaskBL taskBL, WorkspaceAccessService workspaceAccess) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? q, int? projectId, int? assigneeId, int? priority,
        int? status, int? labelId, DateTime? dueBefore, int? workspaceId)
    {
        if (await CheckWorkspaceAsync(workspaceId) is { } denial) return denial;
        var data = await taskBL.GetListAsync(q, projectId, assigneeId, priority, status, labelId, dueBefore);
        if (data is null) return NotFound();
        ViewBag.Projects = data.Projects;
        ViewBag.Users = data.Users;
        ViewBag.Labels = data.Labels;
        ViewBag.Query = q;
        ViewBag.ProjectId = projectId;
        ViewBag.AssigneeId = assigneeId;
        ViewBag.Priority = priority;
        ViewBag.Status = status;
        ViewBag.LabelId = labelId;
        ViewBag.DueBefore = dueBefore;
        return View(data.Tasks);
    }

    [HttpGet]
    [Authorize(Roles = SystemRoles.AdminOrOwner)]
    public async Task<IActionResult> Archived(int? workspaceId)
    {
        if (await CheckWorkspaceAsync(workspaceId) is { } denial) return denial;
        // The Owner role alone means "owns some workspace"; archived tasks need ownership of this one (or Admin).
        if (!await workspaceAccess.CanManageSelectedWorkspaceAsync()) return Forbid();
        var data = await taskBL.GetListAsync(null, null, null, null, null, null, null, archived: true);
        if (data is null) return NotFound();
        ViewBag.Archived = true;
        ViewBag.Projects = data.Projects;
        ViewBag.Users = data.Users;
        ViewBag.Labels = data.Labels;
        return View("Index", data.Tasks);
    }

    private async Task<IActionResult?> CheckWorkspaceAsync(int? requestedWorkspaceId)
    {
        if (await workspaceAccess.GetCurrentUserIdAsync() is null) return Challenge();
        if (!ModelState.IsValid) return BadRequest();

        var selectedWorkspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        if (selectedWorkspaceId is null)
        {
            if (requestedWorkspaceId is int id && await workspaceAccess.GetAccessAsync(id) is null)
                return NotFound();
            return RedirectToAction("Index", "WorkSpace");
        }

        return requestedWorkspaceId.HasValue && requestedWorkspaceId != selectedWorkspaceId ? NotFound() : null;
    }
}
