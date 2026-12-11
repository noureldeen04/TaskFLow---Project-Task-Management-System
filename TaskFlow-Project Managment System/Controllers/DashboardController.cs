using System.Data.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow_Project_Managment_System.Controllers;

[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class DashboardController(
    WorkspaceAccessService workspaceAccess, DashboardBL dashboard, ILogger<DashboardController> logger) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(int overduePage = 1, int? statusProjectId = null,
        CancellationToken cancellationToken = default)
    {
        if (!ModelState.IsValid || overduePage < 1) return BadRequest();
        int? workspaceId = null;
        try
        {
            if (await workspaceAccess.GetCurrentUserIdAsync() is not int userId) return Challenge();
            workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
            if (workspaceId is null) return RedirectToAction(nameof(WorkSpaceController.Index), "WorkSpace");

            var model = await dashboard.GetAsync(workspaceId.Value, userId, overduePage, statusProjectId, cancellationToken);
            return model is null ? RedirectToAction(nameof(WorkSpaceController.Index), "WorkSpace") : View(model);
        }
        catch (DbException exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(exception, "Unable to load analytics for workspace {WorkspaceId}.", workspaceId);
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return View();
        }
    }
}
