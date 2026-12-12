using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Filters;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow_Project_Managment_System.Controllers;

[Authorize]
public class KanbanController(KanbanBL kanbanBL, ProjectBL projects, ProjectSelectionService projectSelection,
    WorkspaceAccessService workspaceAccess) : Controller
{
    [NonAction]
    public override async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (await workspaceAccess.GetCurrentUserIdAsync() is null)
        {
            context.Result = Challenge();
            return;
        }

        var isMove = string.Equals(context.ActionDescriptor.RouteValues["action"], nameof(MoveTask),
            StringComparison.OrdinalIgnoreCase);
        if (!ModelState.IsValid)
        {
            context.Result = isMove ? MoveUnavailable() : BadRequest();
            return;
        }

        if (await workspaceAccess.GetSelectedWorkspaceIdAsync() is null)
        {
            context.Result = isMove ? MoveUnavailable() : RedirectToAction("Index", "WorkSpace");
            return;
        }

        // [Authorize(Roles = AdminOrOwner)] lets any Owner through, but Owner only means "owns some
        // workspace". Management actions also require owning the selected one (or being Admin).
        if (WorkspaceAccessService.RequiresManager(context.ActionDescriptor) &&
            !await workspaceAccess.CanManageSelectedWorkspaceAsync())
        {
            context.Result = Forbid();
            return;
        }

        await next();
    }

    [HttpGet]
    public async Task<IActionResult> Index(int? projectId, int? boardId)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        if (workspaceId is null) return RedirectToAction("Index", "WorkSpace");
        var authorizedProjects = await projects.GetProjectsAsync(archived: false, workspaceId.Value);
        var authorizedProjectIds = authorizedProjects.Select(project => project.Id).ToArray();
        if (projectId is int requestedProjectId && !authorizedProjectIds.Contains(requestedProjectId))
        {
            projectId = null;
            boardId = null;
        }

        projectId ??= await projectSelection.GetSelectedProjectIdAsync(workspaceId.Value, authorizedProjectIds);
        if (projectId is null && boardId is null)
            projectId = authorizedProjects.FirstOrDefault()?.Id;

        if (projectId is int selectedProjectId)
            await projectSelection.SelectAsync(workspaceId.Value, selectedProjectId, authorizedProjectIds);

        var page = await kanbanBL.GetBoardAsync(projectId, boardId);
        if (page is null) return NotFound();
        ViewBag.CanManage = await workspaceAccess.CanManageSelectedWorkspaceAsync();
        ViewBag.Projects = authorizedProjects;
        if (page.Board is not null) ViewBag.Board = page.Board;
        if (page.Project is not null) ViewBag.ProjectId = page.Project.Id;
        return View(page.Project);
    }

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = SystemRoles.AdminOrOwner)]
    public async Task<IActionResult> CreateBoard(int projectId, string title, string? description)
    {
        var boardId = await kanbanBL.CreateBoardAsync(projectId, title, description);
        return boardId is null ? BadRequest() : RedirectToAction(nameof(Index), new { projectId, boardId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = SystemRoles.AdminOrOwner)]
    public async Task<IActionResult> CreateColumn(int boardId, string title, int status, int? projectId)
    {
        var parentProjectId = await kanbanBL.CreateColumnAsync(boardId, title, status, projectId);
        return parentProjectId is null ? BadRequest() : RedirectToAction(nameof(Index), new { projectId = parentProjectId, boardId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = SystemRoles.AdminOrOwner)]
    public async Task<IActionResult> UpdateBoard(int boardId, string title, string? description, int? projectId)
    {
        var parentProjectId = await kanbanBL.UpdateBoardAsync(boardId, title, description, projectId);
        return parentProjectId is null ? BadRequest() : RedirectToAction(nameof(Index), new { projectId = parentProjectId, boardId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = SystemRoles.AdminOrOwner)]
    public async Task<IActionResult> CreateLabel(int projectId, string name, string color)
    {
        if (!await kanbanBL.CreateLabelAsync(projectId, name, color)) return BadRequest();
        return RedirectToAction(nameof(Index), new { projectId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = SystemRoles.AdminOrOwner)]
    public async Task<IActionResult> DeleteLabel(int projectId, int id, int? boardId, bool confirmed)
    {
        if (!confirmed) return BadRequest();
        if (!await kanbanBL.DeleteLabelAsync(projectId, id)) return NotFound();
        return RedirectToAction(nameof(Index), new { projectId, boardId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = SystemRoles.AdminOrOwner)]
    public async Task<IActionResult> DeleteCustomField(int projectId, int id, int? boardId, bool confirmed)
    {
        if (!confirmed) return BadRequest();
        if (!await kanbanBL.DeleteCustomFieldAsync(projectId, id)) return NotFound();
        return RedirectToAction(nameof(Index), new { projectId, boardId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = SystemRoles.AdminOrOwner)]
    public async Task<IActionResult> CreateCustomField(int projectId, string name, int type, bool required = false)
    {
        if (!await kanbanBL.CreateCustomFieldAsync(projectId, name, type, required)) return BadRequest();
        return RedirectToAction(nameof(Index), new { projectId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = SystemRoles.AdminOrOwner)]
    public async Task<IActionResult> RenameColumn(int columnId, string title, int? status, int? boardId, int? projectId)
    {
        var parentProjectId = await kanbanBL.UpdateColumnAsync(columnId, title, status, boardId, projectId);
        return parentProjectId is null ? BadRequest() : RedirectToAction(nameof(Index), new { projectId = parentProjectId, boardId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = SystemRoles.AdminOrOwner)]
    public async Task<IActionResult> ReorderColumn(int columnId, int direction, int? boardId, int? projectId)
    {
        var parentProjectId = await kanbanBL.ReorderColumnAsync(columnId, direction, boardId, projectId);
        return parentProjectId is null ? BadRequest() : RedirectToAction(nameof(Index), new { projectId = parentProjectId, boardId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = SystemRoles.AdminOrOwner)]
    public async Task<IActionResult> DeleteColumn(int columnId, int? boardId, int? projectId)
    {
        var result = await kanbanBL.DeleteColumnAsync(columnId, boardId, projectId);
        if (!result.Found) return NotFound();
        if (result.HasTasks) return BadRequest("Move or delete tasks from this column first.");
        return RedirectToAction(nameof(Index), new { projectId = result.ProjectId, boardId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = SystemRoles.AdminOrOwner)]
    public async Task<IActionResult> ToggleColumn(int columnId, int? boardId, int? projectId)
    {
        var parentProjectId = await kanbanBL.ToggleColumnAsync(columnId, boardId, projectId);
        return parentProjectId is null ? NotFound() : RedirectToAction(nameof(Index), new { projectId = parentProjectId, boardId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = SystemRoles.AdminOrOwner)]
    public async Task<IActionResult> ToggleBoard(int boardId, int? projectId)
    {
        var parentProjectId = await kanbanBL.ToggleBoardAsync(boardId, projectId);
        return parentProjectId is null ? NotFound() : RedirectToAction(nameof(Index), new { projectId = parentProjectId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = SystemRoles.AdminOrOwner)]
    public async Task<IActionResult> DeleteBoard(int boardId, int? projectId)
    {
        var result = await kanbanBL.DeleteBoardAsync(boardId, projectId);
        if (!result.Found) return NotFound();
        if (result.HasTasks) return BadRequest("Move or delete the board's tasks before deleting it.");
        return RedirectToAction(nameof(Index), new { projectId = result.ProjectId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> MoveTask(int taskId, int columnId, int destinationPosition,
        int? projectId, int boardId, int sourceColumnId)
    {
        return await kanbanBL.MoveTaskAsync(taskId, columnId, destinationPosition, projectId, boardId, sourceColumnId)
            ? Ok()
            : MoveUnavailable();
    }

    private BadRequestObjectResult MoveUnavailable() =>
        BadRequest(new { error = "The destination column is unavailable for this task." });
}
