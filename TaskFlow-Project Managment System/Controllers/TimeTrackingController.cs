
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
            return Failure("Choose a task to start the timer.");

        if (!await timeTrackingBL.StartTimerAsync(taskId))
            return Failure("The timer could not be started. You can only track tasks assigned to you, " +
                           "and only one timer can run at a time.");

        TempData["SuccessMessage"] = "Timer started successfully.";

        return RedirectToAction(nameof(Index));
    }

    // Stop Timer
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> StopTimer()
    {
        if (!await timeTrackingBL.StopTimerAsync())
            return Failure("There is no running timer to stop.");

        TempData["SuccessMessage"] = "Timer stopped successfully.";

        return RedirectToAction(nameof(Index));
    }

    // Add Manual Time Entry. Start and end are typed in the browser's local time; utcOffsetMinutes
    // (from JavaScript's getTimezoneOffset) converts them to UTC.
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> AddManualEntry(
        int taskId,
        DateTime? startTime,
        DateTime? endTime,
        string? description,
        int? utcOffsetMinutes)
    {
        if (taskId <= 0 || startTime is null || endTime is null)
            return Failure("Choose a task and enter both a start and an end time.");

        if (utcOffsetMinutes is not (>= -840 and <= 840))
            return Failure("Your time zone could not be detected. Reload the page and try again.");

        var userOffset = TimeSpan.FromMinutes(-utcOffsetMinutes.Value);
        var startUtc = new DateTimeOffset(DateTime.SpecifyKind(startTime.Value, DateTimeKind.Unspecified), userOffset).UtcDateTime;
        var endUtc = new DateTimeOffset(DateTime.SpecifyKind(endTime.Value, DateTimeKind.Unspecified), userOffset).UtcDateTime;

        if (!await timeTrackingBL.AddManualTimeEntryAsync(taskId, startUtc, endUtc, description))
            return Failure("The time entry could not be added. The end must be after the start and not in the future, " +
                           "the task must be assigned to you, and the time must not overlap another entry.");

        TempData["SuccessMessage"] = "Manual time entry added successfully.";

        return RedirectToAction(nameof(Index));
    }

    // Shows the reason on the Time Tracking page instead of a bare 400 page.
    private RedirectToActionResult Failure(string message)
    {
        TempData["ErrorMessage"] = message;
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

