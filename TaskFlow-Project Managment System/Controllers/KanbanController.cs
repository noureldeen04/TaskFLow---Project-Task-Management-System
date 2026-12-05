using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow_Project_Managment_System.Controllers;

[Authorize]
public class KanbanController(KanbanBL kanbanBL) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(int? projectId, int? boardId)
    {
        var page = await kanbanBL.GetBoardAsync(projectId, boardId);
        ViewBag.Projects = page.Projects;
        if (projectId.HasValue && page.Project is null) return NotFound();
        if (page.Board is not null) ViewBag.Board = page.Board;
        if (page.Project is not null) ViewBag.ProjectId = page.Project.Id;
        return View(page.Project);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateBoard(int projectId, string title, string? description)
    {
        var boardId = await kanbanBL.CreateBoardAsync(projectId, title, description);
        return boardId is null ? BadRequest() : RedirectToAction(nameof(Index), new { projectId, boardId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateColumn(int boardId, string title, int status)
    {
        var projectId = await kanbanBL.CreateColumnAsync(boardId, title, status);
        return projectId is null ? BadRequest() : RedirectToAction(nameof(Index), new { projectId, boardId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateBoard(int boardId, string title, string? description)
    {
        var projectId = await kanbanBL.UpdateBoardAsync(boardId, title, description);
        return projectId is null ? BadRequest() : RedirectToAction(nameof(Index), new { projectId, boardId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateLabel(int projectId, string name, string color)
    {
        if (!await kanbanBL.CreateLabelAsync(projectId, name, color)) return BadRequest();
        return RedirectToAction(nameof(Index), new { projectId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateCustomField(int projectId, string name, int type, bool required = false)
    {
        if (!await kanbanBL.CreateCustomFieldAsync(projectId, name, type, required)) return BadRequest();
        return RedirectToAction(nameof(Index), new { projectId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> RenameColumn(int columnId, string title, int? status)
    {
        var projectId = await kanbanBL.UpdateColumnAsync(columnId, title, status);
        return projectId is null ? BadRequest() : RedirectToAction(nameof(Index), new { projectId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ReorderColumn(int columnId, int direction)
    {
        var projectId = await kanbanBL.ReorderColumnAsync(columnId, direction);
        return projectId is null ? BadRequest() : RedirectToAction(nameof(Index), new { projectId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteColumn(int columnId)
    {
        var result = await kanbanBL.DeleteColumnAsync(columnId);
        if (!result.Found) return NotFound();
        if (result.HasTasks) return BadRequest("Move or delete tasks from this column first.");
        return RedirectToAction(nameof(Index), new { projectId = result.ProjectId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleColumn(int columnId)
    {
        var projectId = await kanbanBL.ToggleColumnAsync(columnId);
        return projectId is null ? NotFound() : RedirectToAction(nameof(Index), new { projectId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleBoard(int boardId)
    {
        var projectId = await kanbanBL.ToggleBoardAsync(boardId);
        return projectId is null ? NotFound() : RedirectToAction(nameof(Index), new { projectId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteBoard(int boardId)
    {
        var result = await kanbanBL.DeleteBoardAsync(boardId);
        if (!result.Found) return NotFound();
        if (result.HasTasks) return BadRequest("Move or delete the board's tasks before deleting it.");
        return RedirectToAction(nameof(Index), new { projectId = result.ProjectId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> MoveTask(int taskId, int columnId, int destinationPosition)
    {
        return await kanbanBL.MoveTaskAsync(taskId, columnId, destinationPosition)
            ? Ok()
            : BadRequest(new { error = "The destination column is unavailable for this task." });
    }
}
