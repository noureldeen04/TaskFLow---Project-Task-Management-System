
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow_Project_Managment_System.Controllers;

[Authorize]
public class TimeTrackingController(
    TimeTrackingBL timeTrackingBL,
    WorkspaceAccessService workspaceAccess) : Controller
{
    [NonAction]
    public override async Task OnActionExecutionAsync(
        ActionExecutingContext context,
        ActionExecutionDelegate next)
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

    // Display Time Tracking Dashboard
    
        [HttpGet]
        public async Task<IActionResult> Index()
        {
            ViewBag.ActiveTimer = await timeTrackingBL.GetActiveTimerAsync();
            ViewBag.TimeEntries = await timeTrackingBL.GetMyTimeEntriesAsync();
            ViewBag.AssignedTasks = await timeTrackingBL.GetMyAssignedTasksAsync();

            return View();
        }


    // Start Timer
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> StartTimer(int taskId)
    {
        if (taskId <= 0)
            return BadRequest();

        if (!await timeTrackingBL.StartTimerAsync(taskId))
            return BadRequest("Unable to start timer. Check task assignment or active timer.");

        TempData["SuccessMessage"] = "Timer started successfully.";

        return RedirectToAction(nameof(Index));
    }

    // Stop Timer
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> StopTimer()
    {
        if (!await timeTrackingBL.StopTimerAsync())
            return BadRequest("No active timer found.");

        TempData["SuccessMessage"] = "Timer stopped successfully.";

        return RedirectToAction(nameof(Index));
    }

    // Add Manual Time Entry
    
[HttpPost, ValidateAntiForgeryToken]
public async Task<IActionResult> AddManualEntry(
    int taskId,
    DateTime startTime,
    DateTime endTime,
    string? description,
    int utcOffsetMinutes)
{
    if (!ModelState.IsValid || taskId <= 0)
        return BadRequest();

    if (utcOffsetMinutes is < -840 or > 840)
        return BadRequest("Invalid time zone offset.");

    var userOffset = TimeSpan.FromMinutes(-utcOffsetMinutes);

    var startUtc = new DateTimeOffset(
        DateTime.SpecifyKind(startTime, DateTimeKind.Unspecified),
        userOffset).UtcDateTime;

    var endUtc = new DateTimeOffset(
        DateTime.SpecifyKind(endTime, DateTimeKind.Unspecified),
        userOffset).UtcDateTime;

    if (!await timeTrackingBL.AddManualTimeEntryAsync(
        taskId, startUtc, endUtc, description))
    {
        return BadRequest(
            "Unable to add time entry. Check the task and time range.");
    }

    TempData["SuccessMessage"] =
        "Manual time entry added successfully.";

    return RedirectToAction(nameof(Index));
}


    // Time Tracking Reports
    [HttpGet]
    public async Task<IActionResult> Reports()
    {
        ViewBag.TaskReports = await timeTrackingBL.GetTaskTimeReportAsync();
        ViewBag.TeamReports = await timeTrackingBL.GetTeamProductivityReportAsync();

        return View();
    }

    // Export Timesheet
    [HttpGet]
    public async Task<IActionResult> ExportTimesheet()
    {
        var csv = await timeTrackingBL.ExportTimesheetCsvAsync();

        if (csv is null)
            return NotFound();

        return File(
            csv,
            "text/csv; charset=utf-8",
            $"Timesheet_{DateTime.UtcNow:yyyyMMdd_HHmmss}.csv");
    }
}

