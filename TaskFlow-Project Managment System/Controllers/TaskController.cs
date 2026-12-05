using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Models.ViewModels;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow_Project_Managment_System.Controllers;

[Authorize]
public class TaskController(TaskBL taskBL, UserManager<User> userManager) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Create(int? projectId)
    {
        var model = new TaskFormViewModel { ProjectId = projectId ?? 0 };
        await taskBL.PopulateChoicesAsync(model);
        return View("Form", model);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(TaskFormViewModel model)
    {
        var currentUser = await userManager.GetUserAsync(User);
        if (currentUser is null) return Challenge();
        if (!ModelState.IsValid)
        {
            await taskBL.PopulateChoicesAsync(model);
            return View("Form", model);
        }

        var errors = await taskBL.SaveAsync(model, isEdit: false, currentUser.Id);
        if (errors.Count > 0)
        {
            AddServiceErrors(errors);
            await taskBL.PopulateChoicesAsync(model);
            return View("Form", model);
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
    public async Task<IActionResult> Edit(int id, TaskFormViewModel model)
    {
        var currentUser = await userManager.GetUserAsync(User);
        if (currentUser is null) return Challenge();
        if (id != model.Id) return BadRequest();
        if (!ModelState.IsValid)
        {
            await taskBL.PopulateChoicesAsync(model);
            return View("Form", model);
        }

        var errors = await taskBL.SaveAsync(model, isEdit: true, currentUser.Id);
        if (errors.Count > 0)
        {
            AddServiceErrors(errors);
            await taskBL.PopulateChoicesAsync(model);
            return View("Form", model);
        }
        return RedirectToAction(nameof(Details), new { id });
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
        var currentUser = await userManager.GetUserAsync(User);
        if (currentUser is null) return Challenge();
        if (!await taskBL.ArchiveAsync(id, projectId, currentUser.Id)) return NotFound();
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Restore(int id, int projectId)
    {
        if (!await taskBL.RestoreAsync(id, projectId)) return BadRequest("The task cannot be restored while its project, board, or column is archived.");
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> MoveProject(int id, int projectId, int columnId)
    {
        var result = await taskBL.MoveToProjectAsync(id, projectId, columnId);
        if (!result.Success) return BadRequest(result.Error);
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CopyTask(int id, int projectId, int columnId)
    {
        var currentUser = await userManager.GetUserAsync(User);
        if (currentUser is null) return Challenge();
        var newTaskId = await taskBL.CopyToProjectAsync(id, projectId, columnId, currentUser.Id);
        return newTaskId is null ? BadRequest("Could not copy the task to that project.") : RedirectToAction(nameof(Details), new { id = newTaskId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SetCustomField(int taskId, int fieldId, string? value)
    {
        if (!await taskBL.SetCustomFieldAsync(taskId, fieldId, value)) return BadRequest();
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
    public async Task<IActionResult> ToggleSubtask(int id)
    {
        var taskId = await taskBL.ToggleSubtaskAsync(id);
        return taskId is null ? NotFound() : RedirectToAction(nameof(Details), new { id = taskId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateSubtask(int taskId, int subtaskId, string title)
    {
        if (!await taskBL.UpdateSubtaskAsync(taskId, subtaskId, title)) return BadRequest("The checklist item could not be updated.");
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
        if (!await taskBL.ReorderSubtaskAsync(taskId, subtaskId, destinationPosition)) return BadRequest();
        return RedirectToAction(nameof(Details), new { id = taskId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> UploadAttachment(int taskId, IFormFile? file)
    {
        var currentUser = await userManager.GetUserAsync(User);
        if (currentUser is null) return Challenge();
        if (file is null) return BadRequest("Choose a file to upload.");
        try
        {
            var attachment = await taskBL.UploadAttachmentAsync(taskId, currentUser.Id, file);
            if (attachment is null) return BadRequest("The file, task, or uploader is invalid. Check the allowed file types and size limit.");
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
        var currentUser = await userManager.GetUserAsync(User);
        if (currentUser is null) return Challenge();
        if (!await taskBL.AddCommentAsync(taskId, content, currentUser.Id)) return BadRequest();
        return RedirectToAction(nameof(Details), new { id = taskId });
    }

    private void AddServiceErrors(IEnumerable<string> errors)
    {
        foreach (var error in errors) ModelState.AddModelError(string.Empty, error);
    }
}
