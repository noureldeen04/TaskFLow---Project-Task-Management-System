using System.Net;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Models.Enums;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow.Collaboration.Tests;

public sealed class GanttAuthorizationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GlobalAdminCanOpenCreatorOnlyTimelineAcrossWorkspaces(bool hasMembership)
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(3, SystemRoles.Admin);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        if (!hasMembership)
            (await db.Users.FindAsync(3))!.WorkspaceId = null;
        await SetViewAccessAsync(db, 20, ProjectAccessLevel.ProjectCreatorOnly);

        using var timeline = await fixture.SendAsync("/Gantt/Index/20", userId: 3);
        Assert.Equal(HttpStatusCode.OK, timeline.StatusCode);
        var html = await timeline.Content.ReadAsStringAsync();
        Assert.Contains("Other project", html);
        Assert.Contains("Other fixture", html);
        Assert.DoesNotContain("Active fixture", html);
    }

    [Fact]
    public async Task WorkspaceMemberCanViewTimelineAndOnlyItsActiveTasks()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(2, SystemRoles.User);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        (await db.Tasks.FindAsync(1))!.DueDate = new DateTime(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);
        await SetViewAccessAsync(db, 10, ProjectAccessLevel.WorkspaceMembers);

        using var timeline = await fixture.SendAsync("/Gantt/Index/10");
        Assert.Equal(HttpStatusCode.OK, timeline.StatusCode);
        var html = await timeline.Content.ReadAsStringAsync();
        Assert.Contains("Active fixture", html);
        Assert.Contains("2026-12-15", html);
        Assert.DoesNotContain("Archived fixture", html);
        Assert.DoesNotContain("Other fixture", html);
    }

    [Fact]
    public async Task CreatorOnlyTimelineAndPickerEntryAreVisibleToTheCreator()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(2, SystemRoles.User);
        await fixture.AssignRoleAsync(5, SystemRoles.User);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        (await db.Projects.FindAsync(10))!.CreatedByUserId = 5;
        await SetViewAccessAsync(db, 10, ProjectAccessLevel.ProjectCreatorOnly);

        using var denied = await fixture.SendAsync("/Gantt/Index/10");
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        using var memberPicker = await fixture.SendAsync("/Gantt");
        Assert.Equal(HttpStatusCode.OK, memberPicker.StatusCode);
        Assert.DoesNotContain("First project", await memberPicker.Content.ReadAsStringAsync());

        using var allowed = await fixture.SendAsync("/Gantt/Index/10", userId: 5);
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.Contains("Active fixture", await allowed.Content.ReadAsStringAsync());
        using var creatorPicker = await fixture.SendAsync("/Gantt", userId: 5);
        Assert.Contains("First project", await creatorPicker.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("/Gantt/Index/20")]
    [InlineData("/Gantt/Index?id=20&workspaceId=10")]
    public async Task WorkspaceMemberCannotOpenTimelineFromAnUnauthorizedWorkspace(string path)
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(2, SystemRoles.User);
        using var timeline = await fixture.SendAsync(path);
        Assert.Equal(HttpStatusCode.NotFound, timeline.StatusCode);
    }

    [Fact]
    public async Task ArchivedProjectsStillDoNotHaveATimeline()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(3, SystemRoles.Admin);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        (await db.Projects.FindAsync(20))!.IsArchived = true;
        await db.SaveChangesAsync();

        using var timeline = await fixture.SendAsync("/Gantt/Index/20", userId: 3);
        Assert.Equal(HttpStatusCode.NotFound, timeline.StatusCode);
    }

    private static async Task SetViewAccessAsync(WorkFlowContext db, int projectId, ProjectAccessLevel viewAccess)
    {
        db.ProjectPermissionSettings.Add(new ProjectPermissionSettings { ProjectId = projectId, ViewAccess = viewAccess });
        await db.SaveChangesAsync();
    }
}
