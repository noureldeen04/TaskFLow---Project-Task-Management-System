
using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models.Entities;
using System.Globalization;
using System.Text;

namespace TaskFlow_Project_Managment_System.Services;

public sealed class TimeTrackingBL(
    WorkFlowContext db,
    WorkspaceAccessService workspaceAccess)
{
 // 1. Start Timer
public async Task<bool> StartTimerAsync(int taskId)
{
    var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
    var userId = await workspaceAccess.GetCurrentUserIdAsync();

    if (workspaceId is null || userId is null)
        return false;

    // Check that the task belongs to the selected workspace
    // and is not archived.
    var taskExists = await db.Tasks.AnyAsync(task =>
        task.Id == taskId &&
        task.projects.WorkspaceId == workspaceId &&
        !task.IsArchived &&
        !task.projects.IsArchived &&
        !task.BoardColumn.IsArchived &&
        !task.BoardColumn.Board.IsArchived);

    if (!taskExists)
        return false;

    // Check that the current user is assigned to the task.
    var isAssigned = await db.TaskAssignees.AnyAsync(assignment =>
        assignment.TaskId == taskId &&
        assignment.UserId == userId.Value);

    if (!isAssigned)
        return false;

    // Prevent the user from starting another active timer.
    var hasActiveTimer = await db.TimeEntries.AnyAsync(entry =>
        entry.UserId == userId.Value &&
        entry.EndTime == null);

    if (hasActiveTimer)
        return false;

    // Create the new time entry.
    var timeEntry = new TimeEntry
    {
        TaskId = taskId,
        UserId = userId.Value,
        StartTime = DateTime.UtcNow,
        EndTime = null,
        IsManualEntry = false
    };

    db.TimeEntries.Add(timeEntry);

    try
    {
        await db.SaveChangesAsync();
        return true;
    }
    catch (DbUpdateException)
    {
        // Detach the failed entry from the DbContext.
        db.Entry(timeEntry).State = EntityState.Detached;

        // Check whether another request started a timer
        // for the same user at the same time.
        var hasActiveTimerAfterConflict = await db.TimeEntries.AnyAsync(entry =>
            entry.UserId == userId.Value &&
            entry.EndTime == null);

        if (hasActiveTimerAfterConflict)
            return false;

        throw;
    }
}

    // 2. Stop Timer
    
public async Task<bool> StopTimerAsync()
{
    var userId = await workspaceAccess.GetCurrentUserIdAsync();

    if (userId is null)
        return false;

    var activeEntry = await db.TimeEntries
        .FirstOrDefaultAsync(entry =>
            entry.UserId == userId.Value &&
            entry.EndTime == null);

    if (activeEntry is null)
        return false;

    activeEntry.EndTime = DateTime.UtcNow;

    await db.SaveChangesAsync();

    return true;
}


    // 3. Add Manual Time Entry
    public async Task<bool> AddManualTimeEntryAsync(
        int taskId,
        DateTime startTime,
        DateTime endTime,
        string? description)
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
        var userId = await workspaceAccess.GetCurrentUserIdAsync();

        if (workspaceId is null || userId is null)
            return false;

        if (startTime >= endTime || endTime > DateTime.UtcNow)
            return false;

        if (description?.Length > 1000)
            return false;

        var taskExists = await db.Tasks.AnyAsync(task =>
            task.Id == taskId &&
            task.projects.WorkspaceId == workspaceId &&
            !task.IsArchived &&
            !task.projects.IsArchived &&
            !task.BoardColumn.IsArchived &&
            !task.BoardColumn.Board.IsArchived);

        if (!taskExists)
            return false;

        var isAssigned = await db.TaskAssignees.AnyAsync(assignment =>
            assignment.TaskId == taskId &&
            assignment.UserId == userId.Value);

        if (!isAssigned)
            return false;

        // Prevent overlapping time entries for the same user.
        var hasOverlap = await db.TimeEntries.AnyAsync(entry =>
            entry.UserId == userId.Value &&
            entry.StartTime < endTime &&
            (entry.EndTime == null || entry.EndTime > startTime));

        if (hasOverlap)
            return false;

        var timeEntry = new TimeEntry
        {
            TaskId = taskId,
            UserId = userId.Value,
            StartTime = startTime,
            EndTime = endTime,
            Description = string.IsNullOrWhiteSpace(description)
                ? null
                : description.Trim(),
            IsManualEntry = true
        };

        db.TimeEntries.Add(timeEntry);

        await db.SaveChangesAsync();

        return true;
    }

    // 4. Get Active Timer
    public async Task<TimeEntry?> GetActiveTimerAsync()
    {
        var userId = await workspaceAccess.GetCurrentUserIdAsync();
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();

        if (userId is null || workspaceId is null)
            return null;

        return await db.TimeEntries
            .AsNoTracking()
            .Include(entry => entry.Task)
            .Where(entry =>
                entry.UserId == userId.Value &&
                entry.EndTime == null &&
                entry.Task.projects.WorkspaceId == workspaceId &&
                !entry.Task.IsArchived &&
                !entry.Task.projects.IsArchived &&
                !entry.Task.BoardColumn.IsArchived &&
                !entry.Task.BoardColumn.Board.IsArchived)
            .FirstOrDefaultAsync();
    }

    // 5. Get My Time Entries
    public async Task<IReadOnlyList<TimeEntry>> GetMyTimeEntriesAsync()
    {
        var userId = await workspaceAccess.GetCurrentUserIdAsync();
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();

        if (userId is null || workspaceId is null)
            return [];

        return await db.TimeEntries
            .AsNoTracking()
            .Include(entry => entry.Task)
            .Where(entry =>
                entry.UserId == userId.Value &&
                entry.Task.projects.WorkspaceId == workspaceId)
            .OrderByDescending(entry => entry.StartTime)
            .ToListAsync();
    }

    // 6. Estimated Time vs Actual Time Report
    public async Task<IReadOnlyList<TaskTimeReport>> GetTaskTimeReportAsync()
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();

        if (workspaceId is null)
            return [];

        var tasks = await db.Tasks
            .AsNoTracking()
            .Where(task =>
                task.projects.WorkspaceId == workspaceId &&
                !task.IsArchived &&
                !task.projects.IsArchived &&
                !task.BoardColumn.IsArchived &&
                !task.BoardColumn.Board.IsArchived)
            .Select(task => new
            {
                task.Id,
                task.Title,
                task.EstimatedTime
            })
            .ToListAsync();

        var taskIds = tasks.Select(task => task.Id).ToList();

        var entries = await db.TimeEntries
            .AsNoTracking()
            .Where(entry =>
                taskIds.Contains(entry.TaskId) &&
                entry.EndTime != null)
            .Select(entry => new
            {
                entry.TaskId,
                entry.StartTime,
                EndTime = entry.EndTime!.Value
            })
            .ToListAsync();

        var actualHours = entries
            .GroupBy(entry => entry.TaskId)
            .ToDictionary(
                group => group.Key,
                group => Math.Round(
                    group.Sum(entry =>
                        (decimal)(entry.EndTime - entry.StartTime).TotalHours),
                    2));

        return tasks.Select(task =>
        {
            var actual = actualHours.GetValueOrDefault(task.Id, 0m);

            return new TaskTimeReport(
                task.Id,
                task.Title,
                task.EstimatedTime,
                actual,
                task.EstimatedTime.HasValue
                    ? Math.Round(actual - task.EstimatedTime.Value, 2)
                    : null);
        }).ToList();
    }

    // 7. Team Productivity Report
    public async Task<IReadOnlyList<TeamProductivityReport>>
        GetTeamProductivityReportAsync()
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();

        if (workspaceId is null)
            return [];

        var entries = await db.TimeEntries
            .AsNoTracking()
            .Where(entry =>
                entry.EndTime != null &&
                entry.Task.projects.WorkspaceId == workspaceId &&
                !entry.Task.IsArchived &&
                !entry.Task.projects.IsArchived &&
                !entry.Task.BoardColumn.IsArchived &&
                !entry.Task.BoardColumn.Board.IsArchived)
            .Select(entry => new
            {
                entry.UserId,
                entry.User.FullName,
                entry.StartTime,
                EndTime = entry.EndTime!.Value
            })
            .ToListAsync();

        return entries
            .GroupBy(entry => new { entry.UserId, entry.FullName })
            .Select(group => new TeamProductivityReport(
                group.Key.UserId,
                group.Key.FullName,
                group.Count(),
                Math.Round(
                    group.Sum(entry =>
                        (decimal)(entry.EndTime - entry.StartTime).TotalHours),
                    2)))
            .OrderByDescending(report => report.TotalHours)
            .ToList();
    }

    // 8. Export Timesheet CSV
    public async Task<byte[]?> ExportTimesheetCsvAsync()
    {
        var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();

        if (workspaceId is null)
            return null;

        var entries = await db.TimeEntries
            .AsNoTracking()
            .Where(entry =>
                entry.EndTime != null &&
                entry.Task.projects.WorkspaceId == workspaceId)
            .OrderBy(entry => entry.StartTime)
            .Select(entry => new
            {
                UserName = entry.User.FullName,
                TaskTitle = entry.Task.Title,
                entry.StartTime,
                EndTime = entry.EndTime!.Value,
                entry.Description,
                entry.IsManualEntry
            })
            .ToListAsync();

        var csv = new StringBuilder();

        csv.AppendLine(
            "User,Task,Start Time,End Time,Duration (Hours),Description,Entry Type");

        foreach (var entry in entries)
        {
            var duration = (decimal)(
                entry.EndTime - entry.StartTime).TotalHours;

            csv.AppendLine(string.Join(",",
                EscapeCsv(entry.UserName),
                EscapeCsv(entry.TaskTitle),
                EscapeCsv(entry.StartTime.ToString(
                    "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)),
                EscapeCsv(entry.EndTime.ToString(
                    "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)),
                duration.ToString("F2", CultureInfo.InvariantCulture),
                EscapeCsv(entry.Description ?? string.Empty),
                entry.IsManualEntry ? "Manual" : "Timer"
            ));
        }

        // UTF-8 BOM for Excel compatibility.
        return Encoding.UTF8.GetPreamble()
            .Concat(Encoding.UTF8.GetBytes(csv.ToString()))
            .ToArray();
    }

    // CSV escaping and formula injection protection
    private static string EscapeCsv(string value)
    {
        var trimmed = value.TrimStart();

        if (trimmed.Length > 0 &&
            trimmed[0] is '=' or '+' or '-' or '@')
        {
            value = "'" + value;
        }

        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

        // Get tasks assigned to the current user
        public async Task<IReadOnlyList<AllTask>> GetMyAssignedTasksAsync()
        {
            var workspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync();
            var userId = await workspaceAccess.GetCurrentUserIdAsync();

            if (workspaceId is null || userId is null)
                return [];

            return await db.Tasks
                .AsNoTracking()
                .Include(task => task.projects)
                .Where(task =>
                    task.projects.WorkspaceId == workspaceId &&
                    !task.IsArchived &&
                    !task.projects.IsArchived &&
                    !task.BoardColumn.IsArchived &&
                    !task.BoardColumn.Board.IsArchived &&
                    task.TaskAssignees.Any(assignment =>
                        assignment.UserId == userId.Value))
                .OrderBy(task => task.projects.Name)
                .ThenBy(task => task.Title)
                .ToListAsync();
        }


    // Report Records
    public sealed record TaskTimeReport(
        int TaskId,
        string TaskTitle,
        decimal? EstimatedHours,
        decimal ActualHours,
        decimal? DifferenceHours);

    public sealed record TeamProductivityReport(
        int UserId,
        string UserName,
        int CompletedEntries,
        decimal TotalHours);
}
