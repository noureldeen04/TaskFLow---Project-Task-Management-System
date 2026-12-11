using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models.Entities;

namespace TaskFlow.Collaboration.Tests;

public sealed class TimeTrackingTests
{
    private const string Page = "/TimeTracking";

    private static async Task AssignAsync(CollaborationFixture fixture, int taskId, int userId)
    {
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        db.TaskAssignees.Add(new TaskAssignee { TaskId = taskId, UserId = userId, AssignedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();
    }

    // Follows the redirect with the TempData cookie and returns the Time Tracking page.
    private static async Task<string> FollowAsync(CollaborationFixture fixture, HttpResponseMessage redirect)
    {
        Assert.Equal(HttpStatusCode.Redirect, redirect.StatusCode);
        Assert.Equal(Page, redirect.Headers.Location?.OriginalString);
        var tempData = redirect.Headers.TryGetValues("Set-Cookie", out var cookies)
            ? cookies.FirstOrDefault(cookie => cookie.StartsWith(".AspNetCore.Mvc.CookieTempDataProvider="))?.Split(';')[0]
            : null;
        using var page = await fixture.SendAsync(Page, 2, null, tempData);
        return await page.Content.ReadAsStringAsync();
    }

    [Fact]
    public async Task TimerStartsShowsAUtcStartTimeAndStops()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await AssignAsync(fixture, 1, 2);

        var running = await FollowAsync(fixture,
            await fixture.PostAsync("/TimeTracking/StartTimer", new() { ["taskId"] = "1" }, formPage: Page));
        Assert.Contains("Timer started successfully.", running);
        Assert.Contains("action=\"/TimeTracking/StopTimer\"", running);
        // The live clock parses this in the browser; without the trailing Z it would be read as local time.
        Assert.Matches("data-start-time=\"[0-9T:.\\-]+Z\"", running);

        var stopped = await FollowAsync(fixture, await fixture.PostAsync("/TimeTracking/StopTimer", new(), formPage: Page));
        Assert.Contains("Timer stopped successfully.", stopped);

        await using var scope = fixture.App.Services.CreateAsyncScope();
        var entry = await scope.ServiceProvider.GetRequiredService<WorkFlowContext>().TimeEntries.SingleAsync();
        Assert.Equal(1, entry.TaskId);
        Assert.NotNull(entry.EndTime);
        Assert.False(entry.IsManualEntry);
    }

    [Fact]
    public async Task StartTimeFromSqlServerWithoutAKindIsStillRenderedAsUtc()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await AssignAsync(fixture, 1, 2);
        await using (var scope = fixture.App.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
            // SQL Server's datetime2 comes back with DateTimeKind.Unspecified.
            db.TimeEntries.Add(new TimeEntry
            {
                TaskId = 1, UserId = 2, StartTime = DateTime.SpecifyKind(new DateTime(2026, 12, 11, 8, 30, 0), DateTimeKind.Unspecified)
            });
            await db.SaveChangesAsync();
        }

        using var page = await fixture.SendAsync(Page);
        Assert.Contains("data-start-time=\"2026-12-11T08:30:00.0000000Z\"", await page.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ManualEntryIsConvertedFromTheBrowserTimeZone()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await AssignAsync(fixture, 1, 2);
        var day = DateTime.UtcNow.Date.AddDays(-1);

        // getTimezoneOffset() is -120 in UTC+2: 10:00–11:30 local is 08:00–09:30 UTC.
        var html = await FollowAsync(fixture, await fixture.PostAsync("/TimeTracking/AddManualEntry", new()
        {
            ["taskId"] = "1", ["startTime"] = $"{day:yyyy-MM-dd}T10:00", ["endTime"] = $"{day:yyyy-MM-dd}T11:30",
            ["description"] = "Planning", ["utcOffsetMinutes"] = "-120"
        }, formPage: Page));
        Assert.Contains("Manual time entry added successfully.", html);

        await using var scope = fixture.App.Services.CreateAsyncScope();
        var entry = await scope.ServiceProvider.GetRequiredService<WorkFlowContext>().TimeEntries.SingleAsync();
        Assert.Equal(day.AddHours(8), entry.StartTime);
        Assert.Equal(day.AddHours(9.5), entry.EndTime);
        Assert.Equal("Planning", entry.Description);
        Assert.True(entry.IsManualEntry);
    }

    [Theory]
    [InlineData("/TimeTracking/AddManualEntry", "", "Your time zone could not be detected.")]
    [InlineData("/TimeTracking/AddManualEntry", "-120", "The time entry could not be added.")]
    [InlineData("/TimeTracking/StartTimer", null, "The timer could not be started.")]
    [InlineData("/TimeTracking/StopTimer", null, "There is no running timer to stop.")]
    public async Task FailuresAreExplainedOnThePageInsteadOfABareError(string path, string? offset, string message)
    {
        await using var fixture = await CollaborationFixture.CreateAsync(); // Task 1 is not assigned to user 2.
        var fields = new Dictionary<string, string> { ["taskId"] = "1" };
        if (offset is not null)
        {
            var day = DateTime.UtcNow.Date.AddDays(-1);
            fields["startTime"] = $"{day:yyyy-MM-dd}T10:00";
            fields["endTime"] = $"{day:yyyy-MM-dd}T11:00";
            fields["utcOffsetMinutes"] = offset;
        }

        var html = await FollowAsync(fixture, await fixture.PostAsync(path, fields, formPage: Page));
        Assert.Contains(message, html);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<WorkFlowContext>().TimeEntries.ToListAsync());
    }

    [Fact]
    public async Task RunningTimerOnAnArchivedTaskCanStillBeStopped()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await AssignAsync(fixture, 1, 2);
        using var start = await fixture.PostAsync("/TimeTracking/StartTimer", new() { ["taskId"] = "1" }, formPage: Page);
        await using (var scope = fixture.App.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
            (await db.Tasks.FindAsync(1))!.IsArchived = true;
            await db.SaveChangesAsync();
        }

        using var page = await fixture.SendAsync(Page);
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains("Timer Running", html);
        Assert.Contains("action=\"/TimeTracking/StopTimer\"", html);
        var stopped = await FollowAsync(fixture, await fixture.PostAsync("/TimeTracking/StopTimer", new(), formPage: Page));
        Assert.Contains("Timer stopped successfully.", stopped);
        Assert.DoesNotMatch(new Regex("Timer Running"), stopped);
    }
}
