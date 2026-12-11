using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Models.Enums;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow.Collaboration.Tests;

public sealed class WorkspaceManagementTests
{
    private const string Details = "/WorkSpace/Details/10";

    [Theory]
    [InlineData(SystemRoles.User)]
    [InlineData(SystemRoles.Admin)]
    public async Task OwnerCanUseSwitcherAndCreateWithoutChangingExistingMembership(string role)
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(2, role);
        await fixture.TransferOwnershipAsync(20, 2);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        using var page = await fixture.SendAsync(Details);
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains("<details class=\"tf-workspace-switcher\"", html);
        Assert.Contains("/WorkSpace/Select/20", html);
        Assert.Contains("/WorkSpace/Create", html);
        using var selection = await fixture.PostAsync("/WorkSpace/Select/20", new(), formPage: Details);
        Assert.Equal("/WorkSpace/Details/20", selection.Headers.Location?.OriginalString);

        using var form = await fixture.SendAsync("/WorkSpace/Create");
        form.EnsureSuccessStatusCode();
        Assert.Contains("Create Workspace", await form.Content.ReadAsStringAsync());
        using var result = await fixture.PostAsync("/WorkSpace/Create", new() { ["Name"] = "Additional workspace" }, formPage: Details);

        var workspace = await db.WorkSpaces.SingleAsync(item => item.Name == "Additional workspace");
        Assert.Equal(2, workspace.OwnerId);
        Assert.Equal(10, (await db.Users.FindAsync(2))!.WorkspaceId);
        Assert.Equal(1, (await db.WorkSpaces.FindAsync(10))!.OwnerId);
        Assert.Equal(HttpStatusCode.Redirect, result.StatusCode);
        Assert.Equal($"/WorkSpace/Details/{workspace.Id}", result.Headers.Location?.OriginalString);
        Assert.Contains(result.Headers.GetValues("Set-Cookie"), cookie => cookie.StartsWith("SelectedWorkspaceId="));
    }

    [Theory]
    [InlineData(SystemRoles.User)]
    [InlineData(SystemRoles.Admin)]
    public async Task NonOwnersSeeOnlyMembershipNameAndCannotCreateOrSwitch(string role)
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(2, role);
        using var details = await fixture.SendAsync(Details);
        details.EnsureSuccessStatusCode();
        var html = await details.Content.ReadAsStringAsync();
        Assert.Matches(
            """data-membership-workspace>\s*<div class="tf-workspace-switcher__toggle">\s*<span class="tf-workspace-switcher__name">\s*<i class="bi bi-briefcase" aria-hidden="true"></i>\s*<span>First workspace</span>""",
            html);
        Assert.DoesNotContain("<details class=\"tf-workspace-switcher\"", html);
        Assert.DoesNotContain("tf-workspace-switcher__arrow", html);
        Assert.DoesNotContain("tf-workspace-switcher__menu", html);
        Assert.DoesNotContain("Other workspace", html);
        Assert.DoesNotContain("/WorkSpace/Create", html);
        using var index = await fixture.SendAsync("/WorkSpace");
        Assert.DoesNotContain("createWorkspaceDialog", await index.Content.ReadAsStringAsync());

        using var get = await fixture.SendAsync("/WorkSpace/Create?id=10");
        Assert.Equal(HttpStatusCode.Forbidden, get.StatusCode);
        using var post = await fixture.PostAsync("/WorkSpace/Create/10", new()
        {
            ["Name"] = "Unauthorized workspace", ["OwnerId"] = "1", ["WorkspaceId"] = "10"
        }, formPage: Details);
        Assert.Equal(HttpStatusCode.Forbidden, post.StatusCode);
        using var selection = await fixture.PostAsync("/WorkSpace/Select/10", new(), formPage: Details);
        Assert.Equal(HttpStatusCode.Forbidden, selection.StatusCode);

        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        Assert.Equal(2, await db.WorkSpaces.CountAsync());
        Assert.Equal(10, (await db.Users.FindAsync(2))!.WorkspaceId);
        Assert.Equal(1, (await db.WorkSpaces.FindAsync(10))!.OwnerId);
    }

    [Fact]
    public async Task NonOwnerAdminCannotSwitchWithAnUnsignedOrAnotherAccountsSelection()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(3, SystemRoles.Admin);
        var ownersCookie = await fixture.IssueWorkspaceCookieAsync(20, userId: 4);
        foreach (var cookie in new[] { "SelectedWorkspaceId=20", ownersCookie })
        {
            using var page = await fixture.SendAsync("/Project", 3, null, cookie);
            page.EnsureSuccessStatusCode();
            var html = await page.Content.ReadAsStringAsync();
            Assert.Contains("First project", html);
            Assert.DoesNotContain("Other project", html);
        }
    }

    [Fact]
    public async Task FailedSelectionAfterCreationStillReportsThatTheWorkspaceWasCreated()
    {
        var interceptor = new FailWorkspaceSelection();
        await using var fixture = await CollaborationFixture.CreateAsync(interceptor);
        interceptor.ContextAccessor = fixture.App.Services.GetRequiredService<IHttpContextAccessor>();
        await fixture.TransferOwnershipAsync(20, 2);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        using var result = await fixture.PostAsync("/WorkSpace/Create", new() { ["Name"] = "Saved before selection" }, formPage: Details);
        Assert.Equal("/WorkSpace", result.Headers.Location?.OriginalString);
        Assert.True(await db.WorkSpaces.AnyAsync(workspace => workspace.Name == "Saved before selection" && workspace.OwnerId == 2));
        Assert.Equal(10, (await db.Users.FindAsync(2))!.WorkspaceId);

        var tempData = Assert.Single(result.Headers.GetValues("Set-Cookie"), cookie => cookie.StartsWith(".AspNetCore.Mvc.CookieTempDataProvider="));
        using var page = await fixture.SendAsync("/WorkSpace", 2, null, tempData.Split(';')[0]);
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains("was created.", html);
        Assert.Contains("Select the new workspace from your workspace list.", html);
    }

    [Theory]
    [InlineData(2, false, false, HttpStatusCode.Forbidden)]
    [InlineData(3, true, false, HttpStatusCode.Forbidden)]
    [InlineData(1, true, false, HttpStatusCode.Forbidden)]
    [InlineData(1, false, true, HttpStatusCode.BadRequest)]
    public async Task DeleteControlsAndDirectPostEnforceNonAdminOwnership(int userId, bool isAdmin, bool showDelete, HttpStatusCode expected)
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        if (isAdmin) await fixture.AssignRoleAsync(userId, SystemRoles.Admin);
        using var index = await fixture.SendAsync("/WorkSpace", userId);
        using var details = await fixture.SendAsync(Details, userId);
        Assert.Equal(showDelete, (await index.Content.ReadAsStringAsync()).Contains("deleteWorkspaceDialog-10"));
        Assert.Equal(showDelete, (await details.Content.ReadAsStringAsync()).Contains("deleteWorkspaceDialog"));

        using var result = showDelete
            ? await fixture.SendAsync("/WorkSpace/DeleteConfirmed", userId, new FormUrlEncodedContent(new Dictionary<string, string> { ["id"] = "10" }))
            : await fixture.PostAsync("/WorkSpace/DeleteConfirmed", new() { ["id"] = "10" }, userId, Details);
        Assert.Equal(expected, result.StatusCode);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        Assert.True(await scope.ServiceProvider.GetRequiredService<WorkFlowContext>().WorkSpaces.AnyAsync(workspace => workspace.Id == 10));
    }

    [Fact]
    public async Task OwnerRoleFollowsWorkspaceOwnership()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        Assert.Equal(HttpStatusCode.OK, (await fixture.SendAsync("/WorkSpace/Create", userId: 4)).StatusCode);

        // User 4's only workspace moves to user 1, so user 4 is no longer an owner.
        await fixture.TransferOwnershipAsync(20, 1);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        Assert.DoesNotContain(SystemRoles.Owner, await manager.GetRolesAsync((await manager.FindByIdAsync("4"))!));
        Assert.Contains(SystemRoles.Owner, await manager.GetRolesAsync((await manager.FindByIdAsync("1"))!));

        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.SendAsync("/WorkSpace/Create", userId: 4)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await fixture.SendAsync("/WorkSpace/Create", userId: 1)).StatusCode);
    }

    [Fact]
    public async Task WorkspaceMemberCannotRenameOrEditWorkspaceTheyDoNotOwn()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(2, SystemRoles.User);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        (await db.WorkSpaces.FindAsync(10))!.Description = "Original description";
        (await db.WorkSpaces.FindAsync(20))!.OwnerId = 2;
        await db.SaveChangesAsync();

        using var page = await fixture.SendAsync(Details);
        var html = await page.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Rename Workspace", html);
        Assert.DoesNotContain("Edit Workspace", html);
        using var denied = await fixture.PostAsync("/WorkSpace/Rename", new() { ["id"] = "10", ["name"] = "Changed" }, formPage: Details);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var csrf = await fixture.SendAsync("/WorkSpace/Rename", body: new FormUrlEncodedContent(new Dictionary<string, string> { ["id"] = "10", ["name"] = "Changed" }));
        Assert.Equal(HttpStatusCode.BadRequest, csrf.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.SendAsync("/WorkSpace/Edit/10")).StatusCode);
        using var edit = await fixture.PostAsync("/WorkSpace/Edit",
            new() { ["id"] = "10", ["name"] = " Renamed workspace ", ["description"] = "Changed", ["OwnerId"] = "2" }, formPage: Details);
        Assert.Equal(HttpStatusCode.NotFound, edit.StatusCode);
        var workspace = await db.WorkSpaces.AsNoTracking().SingleAsync(item => item.Id == 10);
        Assert.Equal("First workspace", workspace.Name);
        Assert.Equal("Original description", workspace.Description);
        Assert.Equal(1, workspace.OwnerId);
        Assert.Equal(10, (await db.Users.FindAsync(2))!.WorkspaceId);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(3, true)]
    public async Task OwnerAndAdminCanStillEditWorkspaceNameAndDescription(int actor, bool isAdmin)
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        if (isAdmin) await fixture.AssignRoleAsync(actor, SystemRoles.Admin);
        var workspaceId = isAdmin ? 20 : 10;
        using var page = await fixture.SendAsync($"/WorkSpace/Edit/{workspaceId}", actor);
        page.EnsureSuccessStatusCode();
        using var result = await fixture.PostAsync("/WorkSpace/Edit",
            new() { ["id"] = workspaceId.ToString(), ["name"] = "Edited workspace", ["description"] = "Edited description" }, actor, $"/WorkSpace/Edit/{workspaceId}");
        Assert.Equal(HttpStatusCode.Redirect, result.StatusCode);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var workspace = await scope.ServiceProvider.GetRequiredService<WorkFlowContext>().WorkSpaces.FindAsync(workspaceId);
        Assert.Equal("Edited workspace", workspace!.Name);
        Assert.Equal("Edited description", workspace.Description);
    }

    [Fact]
    public async Task MyWorkspaceSelectsMembershipForUserAndRespectsAdminSelection()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(2, SystemRoles.User);
        await fixture.AssignRoleAsync(3, SystemRoles.Admin);
        await fixture.TransferOwnershipAsync(20, 2);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();

        using var page = await fixture.SendAsync(Details);
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains("My Workspace", html);
        Assert.DoesNotContain("All Workspaces", html);
        Assert.Contains("/WorkSpace/Create", html);
        using var selected = await fixture.PostAsync("/WorkSpace/Select", new() { ["id"] = "20" }, formPage: Details);
        Assert.Equal("/WorkSpace/Details/20", selected.Headers.Location?.OriginalString);
        Assert.Contains(selected.Headers.GetValues("Set-Cookie"), cookie => cookie.StartsWith("SelectedWorkspaceId="));
        using var member = await fixture.PostAsync("/WorkSpace/MyWorkspace", new(), formPage: Details, selectedWorkspaceId: 20);
        Assert.Equal(Details, member.Headers.Location?.OriginalString);
        Assert.Contains(member.Headers.GetValues("Set-Cookie"), cookie => cookie.StartsWith("SelectedWorkspaceId="));
        using var admin = await fixture.PostAsync("/WorkSpace/MyWorkspace", new(), userId: 3, formPage: Details, selectedWorkspaceId: 20);
        Assert.Equal("/WorkSpace/Details/20", admin.Headers.Location?.OriginalString);
        Assert.Equal(10, (await db.Users.FindAsync(3))!.WorkspaceId);
    }

    [Fact]
    public async Task MyWorkspaceWithoutSelectionDoesNotOfferOwnerControlsToNonOwners()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(3, SystemRoles.Admin);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        (await db.Users.FindAsync(3))!.WorkspaceId = null;
        (await db.Users.FindAsync(2))!.WorkspaceId = null;
        await db.SaveChangesAsync();

        using var admin = await fixture.PostAsync("/WorkSpace/MyWorkspace", new(), userId: 3, formPage: "/WorkSpace");
        Assert.Equal("/WorkSpace/ChooseWorkspace", admin.Headers.Location?.OriginalString);
        using var picker = await fixture.SendAsync("/WorkSpace/ChooseWorkspace", 3);
        var html = await picker.Content.ReadAsStringAsync();
        Assert.Contains("No workspace is currently active.", html);
        Assert.DoesNotContain("/WorkSpace/Select", html);
        Assert.DoesNotContain("/WorkSpace/Create", html);
        using var user = await fixture.PostAsync("/WorkSpace/MyWorkspace", new(), formPage: "/WorkSpace");
        Assert.Equal("/WorkSpace/ChooseWorkspace", user.Headers.Location?.OriginalString);
        using var create = await fixture.SendAsync("/WorkSpace/ChooseWorkspace");
        create.EnsureSuccessStatusCode();
        Assert.DoesNotContain("/WorkSpace/Create", await create.Content.ReadAsStringAsync());
    }

    private sealed class FailWorkspaceSelection : SaveChangesInterceptor
    {
        public IHttpContextAccessor? ContextAccessor { get; set; }

        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            var httpContext = ContextAccessor?.HttpContext;
            if (httpContext is not null && eventData.Context!.ChangeTracker.Entries<WorkSpace>()
                .Any(entry => entry.Entity.Name == "Saved before selection"))
            {
                httpContext.Features.Set<IResponseCookiesFeature>(new SelectionFailureCookies(httpContext.Response.Cookies));
            }
            return base.SavedChangesAsync(eventData, result, cancellationToken);
        }
    }

    private sealed class SelectionFailureCookies(IResponseCookies cookies) : IResponseCookiesFeature, IResponseCookies
    {
        public IResponseCookies Cookies => this;
        public void Append(string key, string value) => cookies.Append(key, value);
        public void Append(string key, string value, CookieOptions options)
        {
            if (key == "SelectedWorkspaceId") throw new IOException("Simulated workspace selection failure.");
            cookies.Append(key, value, options);
        }
        public void Delete(string key) => cookies.Delete(key);
        public void Delete(string key, CookieOptions options) => cookies.Delete(key, options);
    }
}
