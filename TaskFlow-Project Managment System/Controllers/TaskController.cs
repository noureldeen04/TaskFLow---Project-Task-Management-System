using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using TaskFlow_Project_Managment_System.Models.ViewModels;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow_Project_Managment_System.Controllers;

[Authorize]
public class TaskController(TaskBL taskBL, WorkspaceAccessService workspaceAccess, TaskDiscussion discussion) : Controller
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

        // [Authorize(Roles = AdminOrOwner)] lets any Owner through, but Owner only means "owns some
        // workspace". Restricted actions also require owning the selected one (or being Admin).
        if (WorkspaceAccessService.RequiresManager(context.ActionDescriptor) &&
            !await workspaceAccess.CanManageSelectedWorkspaceAsync())
        {
            context.Result = Forbid();
            return;
        }

        await next();
    }

    [HttpGet]
    [Authorize(Roles = SystemRoles.AdminOrOwner)]
    public async Task<IActionResult> Create(int? projectId)
    {
        if (!ModelState.IsValid) return BadRequest();
        var model = new TaskFormViewModel { ProjectId = projectId ?? 0 };
        return await taskBL.PopulateChoicesAsync(model) ? View("Form", model) : NotFound();
    }

            [HttpPost, ValidateAntiForgeryToken]
            [Authorize(Roles = SystemRoles.AdminOrOwner)]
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
                if (model.Attachment is not null)
        {
            var upload = await taskBL.UploadAttachmentAsync(model.Id!.Value, model.Attachment);

            if (!upload.Found) return NotFound();

            if (upload.Error is string error)
                TempData["AttachmentError"] = error;
            else
                TempData["AttachmentSuccess"] = "Attachment uploaded.";
        }
                return RedirectToAction(nameof(Details), new { id = model.Id });
            }

    [HttpGet]
    [Authorize(Roles = SystemRoles.AdminOrOwner)]
    public async Task<IActionResult> Edit(int id)
    {
        var model = await taskBL.GetEditModelAsync(id);
        return model is null ? NotFound() : View("Form", model);
    }

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = SystemRoles.AdminOrOwner)]
    public async Task<IActionResult> Edit([FromRoute] int id, TaskFormViewModel model)
    {
        if (id != model.Id) return BadRequest();

        if (ModelState.IsValid)
        {
            var errors = await taskBL.SaveAsync(model, isEdit: true);
            if (errors is null) return NotFound();
            if (errors.Count == 0)
{
    if (model.Attachment is not null)
    {
        var upload = await taskBL.UploadAttachmentAsync(id, model.Attachment);

        if (!upload.Found) return NotFound();

        if (upload.Error is string error)
            TempData["AttachmentError"] = error;
        else
            TempData["AttachmentSuccess"] = "Attachment uploaded.";
    }

    return RedirectToAction(nameof(Details), new { id });
}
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
        // Only Admin and the workspace Owner can open archived tasks; for Users they don't exist (404).
        var page = await taskBL.GetDetailsPageAsync(id, includeArchived: await workspaceAccess.CanManageSelectedWorkspaceAsync());
        if (page.Task is null) return NotFound();
        ViewBag.Projects = page.Projects;
        ViewBag.DestinationColumns = page.DestinationColumns;
        ViewBag.Discussion = await discussion.GetAsync(page.Task);
        return View(page.Task);
    }

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = SystemRoles.AdminOrOwner)]
    public async Task<IActionResult> Delete(int id, [FromServices] ILogger<TaskController> logger)
    {
        try
        {
            if (!await taskBL.DeleteAsync(id)) return NotFound();
            return RedirectToAction("Index", "Tasks");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            logger.LogError(exception, "Unable to delete task {TaskId} and prepare attachment cleanup.", id);
            TempData["AttachmentError"] = "The task could not be deleted. Try again or contact your workspace administrator.";
            return RedirectToAction(nameof(Details), "Task", new { id }, "attachments");
        }
    }

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = SystemRoles.AdminOrOwner)]
    public async Task<IActionResult> Archive(int id, int projectId)
    {
        if (!await taskBL.ArchiveAsync(id, projectId)) return NotFound();
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = SystemRoles.AdminOrOwner)]
    public async Task<IActionResult> Restore(int id, int projectId)
    {
        var result = await taskBL.RestoreAsync(id, projectId);
        if (result == TaskOperationResult.NotFound) return NotFound();
        if (result == TaskOperationResult.Invalid)
            return BadRequest("The task must be archived and its project, board, and column must be active before it can be restored.");
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = SystemRoles.AdminOrOwner)]
    public async Task<IActionResult> MoveProject(int id, int projectId, int columnId)
    {
        var result = await taskBL.MoveToProjectAsync(id, projectId, columnId);
        if (!result.Success) return result.Error is null ? NotFound() : BadRequest(result.Error);
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = SystemRoles.AdminOrOwner)]
    public async Task<IActionResult> CopyTask(int id, int projectId, int columnId)
    {
        var newTaskId = await taskBL.CopyToProjectAsync(id, projectId, columnId);
        return newTaskId is null ? NotFound() : RedirectToAction(nameof(Details), new { id = newTaskId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = SystemRoles.AdminOrOwner)]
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
    [Authorize(Roles = SystemRoles.AdminOrOwner)]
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
    [RequestSizeLimit(AttachmentStorage.UploadRequestLimit)]
    [RequestFormLimits(MultipartBodyLengthLimit = AttachmentStorage.UploadFileLimit)]
    public async Task<IActionResult> UploadAttachment(int taskId, IFormFile? file)
    {
        var result = await taskBL.UploadAttachmentAsync(taskId, file);
        if (!result.Found) return NotFound();
        if (result.Error is string message) TempData["AttachmentError"] = message;
        else TempData["AttachmentSuccess"] = "Attachment uploaded.";
        return RedirectToAction(nameof(Details), "Task", new { id = taskId }, "attachments");
    }

    [HttpGet]
    public async Task<IActionResult> DownloadAttachment(int taskId, int attachmentId)
    {
        var download = await taskBL.DownloadAttachmentAsync(taskId, attachmentId,
            includeArchived: await workspaceAccess.CanManageSelectedWorkspaceAsync());
        if (!download.Found) return NotFound();
        if (download.Content is null)
        {
            TempData["AttachmentError"] = "This attachment's file is unavailable.";
            return RedirectToAction(nameof(Details), "Task", new { id = taskId }, "attachments");
        }
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "no-store";
        return File(download.Content, download.ContentType, download.FileName);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteAttachment(int taskId, int attachmentId)
    {
        var result = await taskBL.DeleteAttachmentAsync(taskId, attachmentId);
        if (!result.Found) return NotFound();
        if (result.Error is string message)
            TempData[result.Deleted ? "AttachmentWarning" : "AttachmentError"] = message;
        else TempData["AttachmentSuccess"] = "Attachment removed.";
        return RedirectToAction(nameof(Details), "Task", new { id = taskId }, "attachments");
    }

    [HttpGet, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> MentionMembers(int taskId, string? query, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest();
        var members = await discussion.FindMembersAsync(taskId, query, cancellationToken);
        return members is null ? NotFound() : Json(members);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> AddComment(DiscussionPostModel form, CancellationToken cancellationToken) =>
        SaveDiscussionAsync(DiscussionAction.AddComment, form, cancellationToken);

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> EditComment(DiscussionPostModel form, CancellationToken cancellationToken) =>
        SaveDiscussionAsync(DiscussionAction.EditComment, form, cancellationToken);

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> DeleteComment(DiscussionPostModel form, CancellationToken cancellationToken) =>
        SaveDiscussionAsync(DiscussionAction.DeleteComment, form, cancellationToken);

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> AddReply(DiscussionPostModel form, CancellationToken cancellationToken) =>
        SaveDiscussionAsync(DiscussionAction.AddReply, form, cancellationToken);

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> EditReply(DiscussionPostModel form, CancellationToken cancellationToken) =>
        SaveDiscussionAsync(DiscussionAction.EditReply, form, cancellationToken);

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> DeleteReply(DiscussionPostModel form, CancellationToken cancellationToken) =>
        SaveDiscussionAsync(DiscussionAction.DeleteReply, form, cancellationToken);

    private async Task<IActionResult> SaveDiscussionAsync(DiscussionAction action, DiscussionPostModel form,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid || form.TaskId <= 0) return BadRequest();
        var url = Url.Action(nameof(Details), new { id = form.TaskId });
        if (url is null) return NotFound();
        var result = await discussion.ExecuteAsync(action, form, url, cancellationToken);
        if (result == DiscussionResult.NotFound) return NotFound();
        if (result == DiscussionResult.Forbidden) return Forbid();

        if (result == DiscussionResult.InvalidContent)
            TempData["DiscussionError"] = "Enter a message that fits within 4,000 characters, including formatting.";
        else
            TempData["DiscussionSuccess"] = action is DiscussionAction.DeleteComment or DiscussionAction.DeleteReply
                ? "Message deleted." : "Message saved.";

        return RedirectToAction(nameof(Details), null, new { id = form.TaskId }, "discussion");
    }

    private void AddServiceErrors(IEnumerable<string> errors)
    {
        foreach (var error in errors) ModelState.AddModelError(string.Empty, error);
    }
}
