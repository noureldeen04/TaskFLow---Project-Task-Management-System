using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Models.Enums;
using TaskFlow_Project_Managment_System.Services;
using Microsoft.AspNetCore.Identity;
using TaskFlow_Project_Managment_System.Models;

namespace TaskFlow.Collaboration.Tests;

public sealed class WorkspaceMembershipTests
{
    [Fact]
    public async Task SettingsListsOwnerAndMembersOfTheRequestedWorkspace()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(3, SystemRoles.Admin);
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
        Assert.DoesNotContain("Promote to Admin", html);
        Assert.Contains("Promote to Admin", await (await fixture.SendAsync("/WorkSpace/Settings/10", userId: 1)).Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.SendAsync("/WorkSpace/Settings/10", userId: 2)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.SendAsync("/WorkSpace/Settings/10", userId: 4)).StatusCode);
    }

    [Theory]
    [InlineData(3, 2)]
    [InlineData(1, 3)]
    public async Task RemovalClearsWorkspaceAccessAndOnlyLinksWithinThatWorkspace(int actorId, int memberId)
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(3, SystemRoles.Admin);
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
        Assert.Equal(new[] { SystemRoles.User }, await scope.ServiceProvider.GetRequiredService<UserManager<User>>().GetRolesAsync(member));
        Assert.Equal(20, (await db.TeamMembers.SingleAsync(link => link.UserId == memberId)).TeamId);
        Assert.Equal(3, (await db.TaskAssignees.SingleAsync(link => link.UserId == memberId)).TaskId);
        Assert.Equal(1, (await db.WorkSpaces.FindAsync(10))!.OwnerId);
        Assert.Equal(ActivityActionType.Removed, (await db.ActivityLogs.SingleAsync()).ActionType);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.SendAsync("/WorkSpace/Details/10", userId: memberId)).StatusCode);
    }

    [Theory]
    [InlineData(3, 1, HttpStatusCode.Forbidden)]
    [InlineData(3, 3, HttpStatusCode.Forbidden)]
    [InlineData(3, 5, HttpStatusCode.Forbidden)] // The legacy workspace role grants no management access.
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

    [Theory]
    [InlineData(2, 2, HttpStatusCode.Forbidden)]
    [InlineData(2, 5, HttpStatusCode.Forbidden)]
    [InlineData(3, 5, HttpStatusCode.Forbidden)]
    [InlineData(1, 4, HttpStatusCode.NotFound)]
    public async Task PromotionRejectsNonOwnersAndTargetsFromOtherWorkspaces(int actor, int target, HttpStatusCode expected)
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(3, SystemRoles.Admin);
        using var response = await fixture.PostAsync("/WorkSpace/PromoteMember", Fields(target), userId: actor,
            formPage: "/WorkSpace/Details/10");
        Assert.Equal(expected, response.StatusCode);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        Assert.Equal(new[] { 3 }, await db.UserRoles.Select(link => link.UserId).ToArrayAsync());
    }

    [Fact]
    public async Task OwnerCanPromoteMemberAndOnlyAdminCanAccessOtherWorkspace()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(2, SystemRoles.User);
        using var denied = await fixture.SendAsync("/WorkSpace/Details/20", userId: 2);
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.PostAsync("/WorkSpace/Select",
            new() { ["id"] = "20" }, formPage: "/WorkSpace/Details/10")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.SendAsync("/WorkSpace/Settings/10", userId: 3)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.SendAsync("/Teams/Create?workspaceId=10", userId: 3)).StatusCode);
        using var legacyMemberDetails = await fixture.SendAsync("/WorkSpace/Details/10", userId: 3);
        var legacyMemberHtml = await legacyMemberDetails.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Workspace Settings", legacyMemberHtml);
        Assert.DoesNotContain("Create Team", legacyMemberHtml);
        Assert.DoesNotContain("Send Invite", legacyMemberHtml);
        Assert.Contains("Leave Workspace", legacyMemberHtml);

        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.SendAsync("/WorkSpace/PromoteMember", userId: 1,
            body: new FormUrlEncodedContent(Fields(2)))).StatusCode);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var promoted = await fixture.PostAsync("/WorkSpace/PromoteMember", Fields(2), userId: 1,
                formPage: "/WorkSpace/Settings/10");
            Assert.Equal(HttpStatusCode.Redirect, promoted.StatusCode);
        }

        Assert.Equal(HttpStatusCode.OK, (await fixture.SendAsync("/WorkSpace/Details/20")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await fixture.SendAsync("/WorkSpace/Settings/20")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await fixture.SendAsync("/Teams/Create?workspaceId=20")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.PostAsync("/WorkSpace/Select",
            new() { ["id"] = "20" }, formPage: "/WorkSpace/Details/10")).StatusCode);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        var member = await db.Users.FindAsync(2);
        Assert.Equal(10, member!.WorkspaceId);
        Assert.Equal(1, (await db.WorkSpaces.FindAsync(10))!.OwnerId);
        Assert.Equal(new[] { SystemRoles.Admin }, await scope.ServiceProvider.GetRequiredService<UserManager<User>>().GetRolesAsync(member));
    }

    [Fact]
    public async Task DemotionRejectsNonOwnersOutsideTargetsSelfAndMissingAntiforgery()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(3, SystemRoles.Admin);
        await fixture.AssignRoleAsync(4, SystemRoles.Admin);

        foreach (var (actor, target, status) in new[]
        {
            (2, 3, HttpStatusCode.Forbidden),
            (3, 3, HttpStatusCode.Forbidden),
            (3, 2, HttpStatusCode.Forbidden),
            (1, 1, HttpStatusCode.Forbidden),
            (1, 4, HttpStatusCode.NotFound)
        })
        {
            using var denied = await fixture.PostAsync("/WorkSpace/DemoteMember", Fields(target), actor, "/WorkSpace/Details/10");
            Assert.Equal(status, denied.StatusCode);
        }
        using var csrf = await fixture.SendAsync("/WorkSpace/DemoteMember", userId: 1, body: new FormUrlEncodedContent(Fields(3)));
        Assert.Equal(HttpStatusCode.BadRequest, csrf.StatusCode);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        Assert.True(await manager.IsInRoleAsync((await manager.FindByIdAsync("3"))!, SystemRoles.Admin));
        Assert.True(await manager.IsInRoleAsync((await manager.FindByIdAsync("4"))!, SystemRoles.Admin));
    }

    [Fact]
    public async Task LeaveDemotesAdminAndOwnerCannotLeave()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(3, SystemRoles.Admin);
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.PostAsync("/WorkSpace/LeaveWorkspace", Fields(1),
            userId: 1, formPage: "/WorkSpace/Details/10")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.PostAsync("/WorkSpace/LeaveWorkspace",
            new() { ["workspaceId"] = "20" }, userId: 3, formPage: "/WorkSpace/Details/10")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await fixture.PostAsync("/WorkSpace/LeaveWorkspace", Fields(1),
            userId: 3, formPage: "/WorkSpace/Details/10")).StatusCode);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        var member = await db.Users.FindAsync(3);
        Assert.Null(member!.WorkspaceId);
        Assert.Equal(new[] { SystemRoles.User }, await scope.ServiceProvider.GetRequiredService<UserManager<User>>().GetRolesAsync(member));
        Assert.Equal(1, (await db.WorkSpaces.FindAsync(10))!.OwnerId);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.SendAsync("/WorkSpace/Details/10", userId: 3)).StatusCode);
    }
}
