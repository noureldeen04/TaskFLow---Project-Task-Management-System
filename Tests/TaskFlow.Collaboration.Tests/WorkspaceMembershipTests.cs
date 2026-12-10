using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow_Project_Managment_System.Context;
using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Models.Enums;

namespace TaskFlow.Collaboration.Tests;

public sealed class WorkspaceMembershipTests
{
    [Fact]
    public async Task SettingsListsOwnerAndMembersOfTheRequestedWorkspace()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        using var details = await fixture.SendAsync("/WorkSpace/Details/10", userId: 1);
        Assert.Contains("/WorkSpace/Settings/10", await details.Content.ReadAsStringAsync());

        using var settings = await fixture.SendAsync("/WorkSpace/Settings/10", userId: 3);
        settings.EnsureSuccessStatusCode();
        var html = await settings.Content.ReadAsStringAsync();
        Assert.Contains("owner@example.invalid", html);
        Assert.Contains("admin@example.invalid", html);
        Assert.Contains("member@example.invalid", html);
        Assert.Contains("second@example.invalid", html);
        Assert.DoesNotContain("outside@example.invalid", html);
        Assert.Contains("Remove Task Member from the workspace", html);
        Assert.DoesNotContain("Remove Workspace Owner from the workspace", html);
        Assert.DoesNotContain("Remove Workspace Admin from the workspace", html);
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.SendAsync("/WorkSpace/Settings/10", userId: 2)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.SendAsync("/WorkSpace/Settings/10", userId: 4)).StatusCode);
    }

    [Theory]
    [InlineData(3, 2)]
    [InlineData(1, 3)]
    public async Task RemovalClearsWorkspaceAccessAndOnlyLinksWithinThatWorkspace(int actorId, int memberId)
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        db.Teams.AddRange(new Team { Id = 10, WorkspaceId = 10, Name = "Local team" },
            new Team { Id = 20, WorkspaceId = 20, Name = "Other team" });
        db.TeamMembers.AddRange(new TeamMember { TeamId = 10, UserId = memberId },
            new TeamMember { TeamId = 20, UserId = memberId });
        db.TaskAssignees.AddRange(new TaskAssignee { TaskId = 1, UserId = memberId },
            new TaskAssignee { TaskId = 3, UserId = memberId });
        await db.SaveChangesAsync();

        using var response = await fixture.PostAsync("/WorkSpace/RemoveMember", Fields(memberId), userId: actorId,
            formPage: "/WorkSpace/Settings/10");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/WorkSpace/Settings/10", response.Headers.Location?.OriginalString);

        db.ChangeTracker.Clear();
        var member = await db.Users.SingleAsync(user => user.Id == memberId);
        Assert.Null(member.WorkspaceId);
        Assert.Equal(WorkspaceRole.Member, member.WorkspaceRole);
        Assert.Equal(20, (await db.TeamMembers.SingleAsync(link => link.UserId == memberId)).TeamId);
        Assert.Equal(3, (await db.TaskAssignees.SingleAsync(link => link.UserId == memberId)).TaskId);
        Assert.Equal(1, (await db.WorkSpaces.FindAsync(10))!.OwnerId);
        Assert.Equal(ActivityActionType.Removed, (await db.ActivityLogs.SingleAsync()).ActionType);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.SendAsync("/WorkSpace/Details/10", userId: memberId)).StatusCode);
    }

    [Theory]
    [InlineData(3, 1, HttpStatusCode.Forbidden)]
    [InlineData(3, 3, HttpStatusCode.Forbidden)]
    [InlineData(3, 5, HttpStatusCode.Forbidden)]
    [InlineData(2, 5, HttpStatusCode.Forbidden)]
    [InlineData(1, 4, HttpStatusCode.NotFound)]
    [InlineData(4, 2, HttpStatusCode.NotFound)]
    public async Task RemovalRejectsProtectedMembersAndUnauthorizedRequests(int actorId, int memberId, HttpStatusCode expected)
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        var secondMember = await db.Users.FindAsync(5);
        secondMember!.WorkspaceRole = WorkspaceRole.Admin;
        await db.SaveChangesAsync();

        using var response = await fixture.PostAsync("/WorkSpace/RemoveMember", Fields(memberId), userId: actorId,
            formPage: actorId == 4 ? "/WorkSpace/Details/20" : "/WorkSpace/Details/10");
        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(3, await db.Users.CountAsync(user => user.WorkspaceId == 10));
        Assert.False(await db.ActivityLogs.AnyAsync());
    }

    [Fact]
    public async Task RemovalRequiresAnAntiforgeryToken()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        using var response = await fixture.SendAsync("/WorkSpace/RemoveMember", userId: 1,
            body: new FormUrlEncodedContent(Fields(2)));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static Dictionary<string, string> Fields(int memberId) =>
        new() { ["workspaceId"] = "10", ["userId"] = memberId.ToString() };
}
