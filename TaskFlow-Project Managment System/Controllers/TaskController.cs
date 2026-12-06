using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using TaskFlow_Project_Managment_System.Models.ViewModels;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow_Project_Managment_System.Controllers;

[Authorize]
public class TaskController(TaskBL taskBL, WorkspaceAccessService workspaceAccess) : Controller
{
    [NonAction]
    public override async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (await workspaceAccess.GetCurrentUserIdAsync() is null)
        {
            context.Result = Challenge();
            return;
        }

        if (await workspaceAccess.GetSelectedWorkspaceIdAsync() is null)
        {
            context.Result = RedirectToAction("Index", "WorkSpace");
            return;
        }

        await next();
    }

    [HttpGet]
    public async Task<IActionResult> Create(int? projectId)
    {
        if (!ModelState.IsValid) return BadRequest();
        var model = new TaskFormViewModel { ProjectId = projectId ?? 0 };
        return await taskBL.PopulateChoicesAsync(model) ? View("Form", model) : NotFound();
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(TaskFormViewModel model)
    {
        model.Id = null;
        if (!ModelState.IsValid)
        {
            return await taskBL.PopulateChoicesAsync(model) ? View("Form", model) : NotFound();
        }

        var errors = await taskBL.SaveAsync(model, isEdit: false);
        if (errors is null) return NotFound();
        if (errors.Count > 0)
        {
            AddServiceErrors(errors);
            return await taskBL.PopulateChoicesAsync(model) ? View("Form", model) : NotFound();
        }
        return RedirectToAction(nameof(Details), new { id = model.Id });
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var model = await taskBL.GetEditModelAsync(id);
        return model is null ? NotFound() : View("Form", model);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit([FromRoute] int id, TaskFormViewModel model)
    {
        if (id != model.Id) return BadRequest();

        if (ModelState.IsValid)
        {
            var errors = await taskBL.SaveAsync(model, isEdit: true);
            if (errors is null) return NotFound();
            if (errors.Count == 0) return RedirectToAction(nameof(Details), new { id });
            AddServiceErrors(errors);
        }

        var current = await taskBL.GetEditModelAsync(id);
        if (current is null) return NotFound();
        if (model.ProjectId != current.ProjectId) return BadRequest("A task cannot change project through the edit form.");

        model.Projects = current.Projects;
        model.Columns = current.Columns;
        model.Users = current.Users;
        model.Labels = current.Labels;
        return View("Form", model);
    }

    [HttpGet]
    public async Task<IActionResult> Details(int id)
    {
        var page = await taskBL.GetDetailsPageAsync(id, includeArchived: true);
        if (page.Task is null) return NotFound();
        ViewBag.Projects = page.Projects;
        ViewBag.DestinationColumns = page.DestinationColumns;
        return View(page.Task);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        if (!await taskBL.DeleteAsync(id)) return NotFound();
        return RedirectToAction("Index", "Tasks");
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Archive(int id, int projectId)
    {
        if (!await taskBL.ArchiveAsync(id, projectId)) return NotFound();
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Restore(int id, int projectId)
    {
        var result = await taskBL.RestoreAsync(id, projectId);
        if (result == TaskOperationResult.NotFound) return NotFound();
        if (result == TaskOperationResult.Invalid)
            return BadRequest("The task must be archived and its project, board, and column must be active before it can be restored.");
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> MoveProject(int id, int projectId, int columnId)
    {
        var result = await taskBL.MoveToProjectAsync(id, projectId, columnId);
        if (!result.Success) return result.Error is null ? NotFound() : BadRequest(result.Error);
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CopyTask(int id, int projectId, int columnId)
    {
        var newTaskId = await taskBL.CopyToProjectAsync(id, projectId, columnId);
        return newTaskId is null ? NotFound() : RedirectToAction(nameof(Details), new { id = newTaskId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SetCustomField(int taskId, int fieldId, string? value)
    {
        var result = await taskBL.SetCustomFieldAsync(taskId, fieldId, value);
        if (result == TaskOperationResult.NotFound) return NotFound();
        if (result == TaskOperationResult.Invalid) return BadRequest();
        return RedirectToAction(nameof(Details), new { id = taskId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> AddSubtask(int taskId, string title)
    {
        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > 200) return BadRequest("Checklist item title must contain 1 to 200 characters.");
        if (!await taskBL.AddSubtaskAsync(taskId, title)) return NotFound();
        return RedirectToAction(nameof(Details), new { id = taskId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleSubtask(int id, int taskId)
    {
        if (!ModelState.IsValid || taskId <= 0) return BadRequest();
        var parentId = await taskBL.ToggleSubtaskAsync(id, taskId);
        return parentId is null ? NotFound() : RedirectToAction(nameof(Details), new { id = parentId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateSubtask(int taskId, int subtaskId, string title)
    {
        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > 200)
            return BadRequest("Checklist item title must contain 1 to 200 characters.");
        if (!await taskBL.UpdateSubtaskAsync(taskId, subtaskId, title)) return NotFound();
        return RedirectToAction(nameof(Details), new { id = taskId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteSubtask(int taskId, int subtaskId)
    {
        if (!await taskBL.DeleteSubtaskAsync(taskId, subtaskId)) return NotFound();
        return RedirectToAction(nameof(Details), new { id = taskId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ReorderSubtask(int taskId, int subtaskId, int destinationPosition)
    {
        if (!await taskBL.ReorderSubtaskAsync(taskId, subtaskId, destinationPosition)) return NotFound();
        return RedirectToAction(nameof(Details), new { id = taskId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> UploadAttachment(int taskId, IFormFile? file)
    {
        try
        {
            var result = await taskBL.UploadAttachmentAsync(taskId, file);
            if (result == TaskOperationResult.NotFound) return NotFound();
            if (result == TaskOperationResult.Invalid)
                return BadRequest(file is null ? "Choose a file to upload." : "Check the allowed file types and size limit.");
        }
        catch (InvalidOperationException exception) { return BadRequest(exception.Message); }
        return RedirectToAction(nameof(Details), new { id = taskId });
    }

    [HttpGet]
    public async Task<IActionResult> DownloadAttachment(int taskId, int attachmentId)
    {
        var download = await taskBL.DownloadAttachmentAsync(taskId, attachmentId);
        return download.Content is null ? NotFound() : File(download.Content, download.ContentType, download.FileName);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteAttachment(int taskId, int attachmentId)
    {
        if (!await taskBL.DeleteAttachmentAsync(taskId, attachmentId)) return NotFound();
        return RedirectToAction(nameof(Details), new { id = taskId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> AddComment(int taskId, string content)
    {
        var result = await taskBL.AddCommentAsync(taskId, content);
        if (result == TaskOperationResult.NotFound) return NotFound();
        if (result == TaskOperationResult.Invalid) return BadRequest();
        return RedirectToAction(nameof(Details), new { id = taskId });
    }

    private void AddServiceErrors(IEnumerable<string> errors)
    {
        foreach (var error in errors) ModelState.AddModelError(string.Empty, error);
    }
}
