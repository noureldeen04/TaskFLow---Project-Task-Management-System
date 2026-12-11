using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Services;
using TaskState = TaskFlow_Project_Managment_System.Models.Enums.TaskStatus.Taskstatus;

namespace TaskFlow.Collaboration.Tests;

public sealed class DashboardStatusTests
{
    // Workspace 10 gets a second project that sorts first by name ("Alpha project"):
    // task 11 (To do, assigned to user 2) and tasks 12 and 13 (Done, unassigned).
    // The fixture's "First project" (10) has task 1 (To do, unassigned) and archived task 2.
    private static async Task<CollaborationFixture> CreateAsync()
    {
        var fixture = await CollaborationFixture.CreateAsync();
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        db.Projects.Add(new Project { Id = 11, Name = "Alpha project", WorkspaceId = 10, CreatedByUserId = 1 });
        db.Boards.Add(new Board { Id = 11, ProjectId = 11, Title = "Alpha board" });
        db.BoardColumns.AddRange(new BoardColumn { Id = 11, BoardId = 11, Title = "To do", Status = TaskState.ToDo },
            new BoardColumn { Id = 12, BoardId = 11, Title = "Done", Status = TaskState.Done, Order = 1 });
        db.Tasks.AddRange(new AllTask { Id = 11, Title = "Alpha open", ProjectId = 11, BoardColumnId = 11, CreatedByUserId = 1 },
            new AllTask { Id = 12, Title = "Alpha done", ProjectId = 11, BoardColumnId = 12, CreatedByUserId = 1 },
            new AllTask { Id = 13, Title = "Alpha done too", ProjectId = 11, BoardColumnId = 12, CreatedByUserId = 1 });
        db.TaskAssignees.Add(new TaskAssignee { TaskId = 11, UserId = 2, AssignedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();
        return fixture;
    }

    private static async Task<string> DashboardAsync(CollaborationFixture fixture, int userId, string query = "")
    {
        var cookie = userId == 1 ? await fixture.IssueWorkspaceCookieAsync(10, 1) : null;
        using var page = await fixture.SendAsync("/Dashboard" + query, userId, null, cookie);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        return await page.Content.ReadAsStringAsync();
    }

    private static string StatusSection(string html) =>
        Regex.Match(html, "<section id=\"task-status\".*?</section>", RegexOptions.Singleline).Value;

    private static int Count(string section, string status) =>
        int.Parse(Regex.Match(section, $"data-label=\"{status}\" data-count=\"(\\d+)\"").Groups[1].Value);

    private static string[] Options(string section) =>
        Regex.Matches(section, "<option value=\"(\\d+)\"").Select(match => match.Groups[1].Value).ToArray();

    private static string? Selected(string section) =>
        Regex.Match(section, "<option value=\"(\\d+)\" selected=\"selected\"").Groups[1] is { Success: true } group ? group.Value : null;

    [Fact]
    public async Task OwnerSeesEveryProjectWithTheFirstSelectedAndCanSwitch()
    {
        await using var fixture = await CreateAsync();

        var first = StatusSection(await DashboardAsync(fixture, 1));
        Assert.Equal(new[] { "11", "10" }, Options(first)); // Ordered by name: Alpha, First.
        Assert.Equal("11", Selected(first));
        Assert.Equal(1, Count(first, "To do"));
        Assert.Equal(2, Count(first, "Done"));

        var other = StatusSection(await DashboardAsync(fixture, 1, "?statusProjectId=10"));
        Assert.Equal("10", Selected(other));
        Assert.Equal(1, Count(other, "To do")); // The archived task is not counted.
        Assert.Equal(0, Count(other, "Done"));
    }

    [Fact]
    public async Task AdminSeesEveryProjectToo()
    {
        await using var fixture = await CreateAsync();
        await fixture.AssignRoleAsync(3, SystemRoles.Admin);

        var section = StatusSection(await DashboardAsync(fixture, 3));
        Assert.Equal(new[] { "11", "10" }, Options(section));
        Assert.Equal(2, Count(section, "Done"));
    }

    [Fact]
    public async Task UserSeesOnlyProjectsWithTheirTasksAndOnlyTheirOwnCounts()
    {
        await using var fixture = await CreateAsync();
        await fixture.AssignRoleAsync(2, SystemRoles.User);

        var section = StatusSection(await DashboardAsync(fixture, 2));
        Assert.Equal(new[] { "11" }, Options(section)); // No assigned tasks in "First project".
        Assert.Equal("11", Selected(section));
        Assert.Equal(1, Count(section, "To do"));
        Assert.Equal(0, Count(section, "Done")); // The two Done tasks are not assigned to user 2.
        Assert.Contains("Your assigned tasks", section);

        // A project the user cannot pick falls back to the default instead of exposing its counts.
        var forced = StatusSection(await DashboardAsync(fixture, 2, "?statusProjectId=10"));
        Assert.Equal("11", Selected(forced));
        Assert.Equal(1, Count(forced, "To do"));
    }

    [Fact]
    public async Task UserWithoutAssignedTasksSeesAnEmptyState()
    {
        await using var fixture = await CreateAsync();
        await fixture.AssignRoleAsync(5, SystemRoles.User);

        var section = StatusSection(await DashboardAsync(fixture, 5));
        Assert.Contains("No tasks are assigned to you yet.", section);
        Assert.Empty(Options(section));
        Assert.DoesNotContain("data-status-row", section);
    }
}
