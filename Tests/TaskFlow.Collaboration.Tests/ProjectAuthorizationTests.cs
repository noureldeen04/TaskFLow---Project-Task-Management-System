using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Models.Enums;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow.Collaboration.Tests;

public sealed class ProjectAuthorizationTests
{
    private const string WorkspaceForm = "/WorkSpace/Details/10";

    [Fact]
    public async Task GlobalAdminCanViewAndManageCreatorOnlyProjectsAcrossWorkspaces()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(3, SystemRoles.Admin);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        await SaveAccessAsync(db, 20, ProjectAccessLevel.ProjectCreatorOnly, ProjectAccessLevel.ProjectCreatorOnly);

        using var listing = await fixture.SendAsync("/Project?workspaceId=20", userId: 3);
        listing.EnsureSuccessStatusCode();
        var html = await listing.Content.ReadAsStringAsync();
        Assert.Contains("Other project", html);
        Assert.DoesNotContain("First project", html);

        foreach (var action in new[] { "Details", "Settings", "Permissions" })
        {
            using var page = await fixture.SendAsync($"/Project/{action}/20", userId: 3);
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        }
        using var settings = await fixture.PostAsync("/Project/Settings/20", Settings(20, 20), userId: 3, formPage: WorkspaceForm);
        Assert.Equal(HttpStatusCode.Redirect, settings.StatusCode);
        using var permissions = await fixture.PostAsync("/Project/Permissions/20", Permissions(20), userId: 3, formPage: WorkspaceForm);
        Assert.Equal(HttpStatusCode.Redirect, permissions.StatusCode);
        Assert.Equal("Updated project", (await db.Projects.AsNoTracking().SingleAsync(project => project.Id == 20)).Name);
        Assert.Equal(ProjectAccessLevel.WorkspaceMembers,
            (await db.ProjectPermissionSettings.AsNoTracking().SingleAsync(settings => settings.ProjectId == 20)).EditAccess);
    }

    [Fact]
    public async Task WorkspaceAndProjectIdsCannotMoveAUserAcrossWorkspaceBoundaries()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(2, SystemRoles.User);
        foreach (var path in new[] { "/Project?workspaceId=20", "/Project/Details/20", "/Project/Settings/20", "/Project/Permissions/20" })
        {
            using var response = await fixture.SendAsync(path);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        foreach (var action in new[] { "Settings", "Permissions", "Archive", "Restore", "Delete" })
        {
            using var result = await fixture.PostAsync($"/Project/{action}/20", Settings(20, 20), userId: 1, formPage: WorkspaceForm);
            Assert.Equal(HttpStatusCode.NotFound, result.StatusCode);
        }

        using var mismatchedProject = await fixture.PostAsync("/Project/Settings/10", Settings(20, 10), userId: 1, formPage: WorkspaceForm);
        Assert.Equal(HttpStatusCode.BadRequest, mismatchedProject.StatusCode);
        using var mismatchedAcl = await fixture.PostAsync("/Project/Permissions/10", Permissions(20), userId: 1, formPage: WorkspaceForm);
        Assert.Equal(HttpStatusCode.BadRequest, mismatchedAcl.StatusCode);
        using var mismatchedWorkspace = await fixture.PostAsync("/Project/Settings/10", Settings(10, 20), userId: 1, formPage: WorkspaceForm);
        Assert.Contains("A project must remain in its workspace.", await mismatchedWorkspace.Content.ReadAsStringAsync());

        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        Assert.Equal(new[] { 10, 20 }, await db.Projects.OrderBy(project => project.Id).Select(project => project.WorkspaceId).ToArrayAsync());
        Assert.All(await db.Projects.ToListAsync(), project => Assert.False(project.IsArchived));
    }

    [Fact]
    public async Task AUserWithAccessToTwoWorkspacesCanOnlyOpenProjectsInTheSelectedWorkspace()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(2, SystemRoles.User);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        var ownedWorkspace = (await db.WorkSpaces.FindAsync(20))!;
        ownedWorkspace.OwnerId = 2;
        await db.SaveChangesAsync();

        Assert.Equal(HttpStatusCode.OK, (await fixture.SendAsync("/Project/Details/10")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.SendAsync("/Project/Details/20")).StatusCode);
        using var selected = await fixture.PostAsync("/WorkSpace/Select", new() { ["id"] = "20" }, formPage: WorkspaceForm);
        var cookie = Assert.Single(selected.Headers.GetValues("Set-Cookie"), value => value.StartsWith("SelectedWorkspaceId=")).Split(';')[0];

        async Task<HttpStatusCode> Visit(int projectId)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"/Project/Details/{projectId}");
            request.Headers.Add("X-Fixture-User", "2");
            request.Headers.Add("Cookie", cookie);
            using var response = await fixture.Client.SendAsync(request);
            return response.StatusCode;
        }

        Assert.Equal(HttpStatusCode.OK, await Visit(20));
        Assert.Equal(HttpStatusCode.NotFound, await Visit(10));
        Assert.Equal(10, (await db.Users.FindAsync(2))!.WorkspaceId);
    }

    [Fact]
    public async Task ProjectVisibilityAndEditingFollowIndependentSettingsWithinTheCurrentWorkspace()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(2, SystemRoles.User);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();

        using var view = await fixture.SendAsync("/Project/Details/10");
        view.EnsureSuccessStatusCode();
        Assert.DoesNotContain("Project settings", await view.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.SendAsync("/Project/Settings/10")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.PostAsync("/Project/Settings/10", Settings(10, 10), formPage: WorkspaceForm)).StatusCode);

        await SaveAccessAsync(db, 10, ProjectAccessLevel.WorkspaceMembers, ProjectAccessLevel.WorkspaceMembers);
        using var edit = await fixture.SendAsync("/Project/Settings/10");
        edit.EnsureSuccessStatusCode();
        Assert.DoesNotContain("View/Edit Permissions", await edit.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Redirect, (await fixture.PostAsync("/Project/Settings/10", Settings(10, 10), formPage: WorkspaceForm)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.PostAsync("/Project/Permissions/10", Permissions(10), formPage: WorkspaceForm)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.PostAsync("/Project/Delete/10", new(), formPage: WorkspaceForm)).StatusCode);

        await SaveAccessAsync(db, 10, ProjectAccessLevel.ProjectCreatorOnly, ProjectAccessLevel.WorkspaceMembers);
        Assert.DoesNotContain("Updated project", await (await fixture.SendAsync("/Project")).Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.SendAsync("/Project/Details/10")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.PostAsync("/Project/Settings/10", Settings(10, 10), formPage: WorkspaceForm)).StatusCode);

        var project = await db.Projects.FindAsync(10);
        project!.CreatedByUserId = 2;
        await SaveAccessAsync(db, 10, ProjectAccessLevel.ProjectCreatorOnly, ProjectAccessLevel.ProjectCreatorOnly);
        Assert.Equal(HttpStatusCode.OK, (await fixture.SendAsync("/Project/Details/10")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await fixture.PostAsync("/Project/Settings/10", Settings(10, 10), formPage: WorkspaceForm)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.SendAsync("/Project/Details/10", userId: 1)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.SendAsync("/Project/Details/10", userId: 4)).StatusCode);
    }

    [Fact]
    public async Task OnlyWorkspaceManagersCanCreateAndSubmittedWorkspaceMustMatchAuthorizedScope()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        using var legacyUser = await fixture.SendAsync("/Project/Create", userId: 3);
        Assert.Equal(HttpStatusCode.Forbidden, legacyUser.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.PostAsync("/Project/Create", Create(10), userId: 3, formPage: WorkspaceForm)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.PostAsync("/Project/Create?workspaceId=20", Create(20), userId: 1, formPage: WorkspaceForm)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.PostAsync("/Project/Create", Create(20), userId: 1, formPage: WorkspaceForm)).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await fixture.PostAsync("/Project/Create", Create(10), userId: 1, formPage: WorkspaceForm)).StatusCode);

        await fixture.AssignRoleAsync(3, SystemRoles.Admin);
        using var adminForm = await fixture.SendAsync("/Project/Create?workspaceId=20", userId: 3);
        adminForm.EnsureSuccessStatusCode();
        Assert.Contains("Other workspace", await adminForm.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.PostAsync("/Project/Create?workspaceId=20", Create(10), userId: 3, formPage: WorkspaceForm)).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await fixture.PostAsync("/Project/Create?workspaceId=20", Create(20), userId: 3, formPage: WorkspaceForm)).StatusCode);

        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        var created = await db.Projects.Include(project => project.PermissionSettings)
            .Where(project => project.Name == "New project").OrderBy(project => project.WorkspaceId).ToListAsync();
        Assert.Equal(new[] { (10, 1), (20, 3) }, created.Select(project => (project.WorkspaceId, project.CreatedByUserId)));
        Assert.All(created, project => Assert.Equal(ProjectAccessLevel.ProjectCreatorOnly, project.PermissionSettings!.EditAccess));
    }

    [Fact]
    public async Task RegularUserCannotListOrOpenArchivedProjectsEvenAsTheProjectCreator()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(2, SystemRoles.User);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        var archived = (await db.Projects.FindAsync(10))!;
        archived.IsArchived = true;
        archived.CreatedByUserId = 2;
        db.Projects.Add(new Project { Name = "Active workspace project", WorkspaceId = 10, CreatedByUserId = 2 });
        await SaveAccessAsync(db, 10, ProjectAccessLevel.WorkspaceMembers, ProjectAccessLevel.WorkspaceMembers);

        using var listing = await fixture.SendAsync("/Project");
        listing.EnsureSuccessStatusCode();
        var html = await listing.Content.ReadAsStringAsync();
        Assert.Contains("Active workspace project", html);
        Assert.DoesNotContain("First project", html);
        Assert.DoesNotContain("archived=true", html);

        using var workspace = await fixture.SendAsync(WorkspaceForm);
        var workspaceHtml = await workspace.Content.ReadAsStringAsync();
        Assert.Contains("Active workspace project", workspaceHtml);
        Assert.DoesNotContain("First project", workspaceHtml);

        using var archive = await fixture.SendAsync("/Project?workspaceId=10&archived=true");
        Assert.Equal(HttpStatusCode.Forbidden, archive.StatusCode);
        foreach (var path in new[] { "/Project/Details/10", "/Project/Details?id=10", "/Project/Settings/10" })
        {
            using var denied = await fixture.SendAsync(path);
            Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        }
        using var restore = await fixture.PostAsync("/Project/Restore/10", new(), formPage: WorkspaceForm);
        Assert.Equal(HttpStatusCode.NotFound, restore.StatusCode);
        Assert.True(await db.Projects.Where(project => project.Id == 10).Select(project => project.IsArchived).SingleAsync());
    }

    [Theory]
    [InlineData(1, 10, false)]
    [InlineData(3, 20, true)]
    public async Task WorkspaceOwnerAndGlobalAdminCanOpenArchiveAndRestoreProjects(int actor, int workspaceId, bool isAdmin)
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        if (isAdmin) await fixture.AssignRoleAsync(actor, SystemRoles.Admin);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        var projectId = workspaceId; // The fixture has one project per workspace with matching IDs.
        await SaveAccessAsync(db, projectId, ProjectAccessLevel.ProjectCreatorOnly, ProjectAccessLevel.ProjectCreatorOnly);
        var name = await db.Projects.Where(project => project.Id == projectId).Select(project => project.Name).SingleAsync();

        using var active = await fixture.SendAsync($"/Project?workspaceId={workspaceId}", actor);
        active.EnsureSuccessStatusCode();
        Assert.Contains("archived=true", await active.Content.ReadAsStringAsync());
        using var archived = await fixture.PostAsync($"/Project/Archive/{projectId}", new(), actor, WorkspaceForm);
        Assert.Equal(HttpStatusCode.Redirect, archived.StatusCode);
        Assert.True(await db.Projects.Where(project => project.Id == projectId).Select(project => project.IsArchived).SingleAsync());

        using var listed = await fixture.SendAsync($"/Project?workspaceId={workspaceId}&archived=true", actor);
        listed.EnsureSuccessStatusCode();
        var archiveHtml = await listed.Content.ReadAsStringAsync();
        Assert.Contains(name, archiveHtml);
        Assert.Contains(">Restore</button>", archiveHtml);
        using var details = await fixture.SendAsync($"/Project/Details/{projectId}", actor);
        details.EnsureSuccessStatusCode();
        Assert.Contains("Restore project", await details.Content.ReadAsStringAsync());

        using var restored = await fixture.PostAsync($"/Project/Restore/{projectId}", new(), actor, WorkspaceForm);
        Assert.Equal(HttpStatusCode.Redirect, restored.StatusCode);
        Assert.False(await db.Projects.Where(project => project.Id == projectId).Select(project => project.IsArchived).SingleAsync());
    }

    [Fact]
    public async Task WorkspaceOwnershipDoesNotOverrideExistingProjectPermissionsInArchive()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        var project = (await db.Projects.FindAsync(10))!;
        project.CreatedByUserId = 2;
        project.IsArchived = true;
        await SaveAccessAsync(db, 10, ProjectAccessLevel.ProjectCreatorOnly, ProjectAccessLevel.ProjectCreatorOnly);

        using var listing = await fixture.SendAsync("/Project?archived=true", userId: 1);
        listing.EnsureSuccessStatusCode();
        Assert.DoesNotContain("First project", await listing.Content.ReadAsStringAsync());
        using var denied = await fixture.SendAsync("/Project/Details/10", userId: 1);
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);

        await SaveAccessAsync(db, 10, ProjectAccessLevel.WorkspaceMembers, ProjectAccessLevel.ProjectCreatorOnly);
        using var view = await fixture.SendAsync("/Project/Details/10", userId: 1);
        view.EnsureSuccessStatusCode();
        Assert.DoesNotContain("Restore project", await view.Content.ReadAsStringAsync());
        using var restore = await fixture.PostAsync("/Project/Restore/10", new(), userId: 1, formPage: WorkspaceForm);
        Assert.Equal(HttpStatusCode.Forbidden, restore.StatusCode);
    }

    [Fact]
    public async Task LifecycleRequiresManagementAndRetainsArchiveRestoreAndDeleteBehavior()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        db.Projects.Add(new Project { Id = 21, WorkspaceId = 20, CreatedByUserId = 4, Name = "Delete fixture" });
        await db.SaveChangesAsync();
        await SaveAccessAsync(db, 10, ProjectAccessLevel.WorkspaceMembers, ProjectAccessLevel.WorkspaceMembers);

        foreach (var action in new[] { "Archive", "Restore", "Delete" })
        {
            Assert.Equal(HttpStatusCode.Forbidden,
                (await fixture.PostAsync($"/Project/{action}/10", new(), formPage: WorkspaceForm)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest,
                (await fixture.SendAsync($"/Project/{action}/10", userId: 1, body: new FormUrlEncodedContent(new Dictionary<string, string>()))).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Redirect, (await fixture.PostAsync("/Project/Archive/10", new(), userId: 1, formPage: WorkspaceForm)).StatusCode);
        Assert.True(await db.Tasks.Where(task => task.Id == 1).Select(task => task.IsArchived).SingleAsync());
        Assert.Contains("First project", await (await fixture.SendAsync("/Project?archived=true", userId: 1)).Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Redirect, (await fixture.PostAsync("/Project/Restore/10", new(), userId: 1, formPage: WorkspaceForm)).StatusCode);
        Assert.False(await db.Tasks.Where(task => task.Id == 1).Select(task => task.IsArchived).SingleAsync());
        Assert.True(await db.Tasks.Where(task => task.Id == 2).Select(task => task.IsArchived).SingleAsync());

        await fixture.AssignRoleAsync(3, SystemRoles.Admin);
        Assert.Equal(HttpStatusCode.Redirect, (await fixture.PostAsync("/Project/Delete/21", new(), userId: 3, formPage: WorkspaceForm)).StatusCode);
        Assert.False(await db.Projects.AnyAsync(project => project.Id == 21));
        Assert.True(await db.Projects.AnyAsync(project => project.Id == 20));
        Assert.Equal(4, (await db.WorkSpaces.FindAsync(20))!.OwnerId);
    }

    private static async Task SaveAccessAsync(WorkFlowContext db, int projectId, ProjectAccessLevel view, ProjectAccessLevel edit)
    {
        var settings = await db.ProjectPermissionSettings.FindAsync(projectId);
        if (settings is null)
        {
            settings = new ProjectPermissionSettings { ProjectId = projectId };
            db.ProjectPermissionSettings.Add(settings);
        }
        settings.ViewAccess = view;
        settings.EditAccess = edit;
        await db.SaveChangesAsync();
    }

    private static Dictionary<string, string> Settings(int id, int workspaceId) =>
        new() { ["Id"] = id.ToString(), ["WorkspaceId"] = workspaceId.ToString(), ["Name"] = "Updated project" };

    private static Dictionary<string, string> Permissions(int id) =>
        new() { ["ProjectId"] = id.ToString(), ["ViewAccess"] = "ProjectCreatorOnly", ["EditAccess"] = "WorkspaceMembers" };

    private static Dictionary<string, string> Create(int workspaceId) =>
        new() { ["WorkspaceId"] = workspaceId.ToString(), ["Name"] = "New project", ["Template"] = "Basic" };
}
