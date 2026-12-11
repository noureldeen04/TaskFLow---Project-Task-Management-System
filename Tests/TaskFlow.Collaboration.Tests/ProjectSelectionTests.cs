using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow.Collaboration.Tests;

public sealed class ProjectSelectionTests
{
    [Fact]
    public async Task KanbanAndGanttShareAuthorizedProjectSelectionAcrossRefreshes()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(2, SystemRoles.User);
        await using (var scope = fixture.App.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
            db.Projects.Add(new Project
            {
                Id = 30,
                Name = "Second workspace project",
                WorkspaceId = 10,
                CreatedByUserId = 2
            });
            await db.SaveChangesAsync();
        }

        var workspaceCookie = await fixture.IssueWorkspaceCookieAsync(10, 2);
        using var kanbanA = await fixture.SendAsync("/Kanban?projectId=10", 2, null, workspaceCookie);
        var projectCookie = ProjectCookie(kanbanA);

        using var ganttA = await fixture.SendAsync("/Gantt", 2, null, Cookies(workspaceCookie, projectCookie));
        Assert.Contains("value=\"10\" selected", await ganttA.Content.ReadAsStringAsync());

        using var ganttB = await fixture.SendAsync("/Gantt/Index/30", 2, null, Cookies(workspaceCookie, projectCookie));
        Assert.Contains("Second workspace project", await ganttB.Content.ReadAsStringAsync());
        projectCookie = ProjectCookie(ganttB);

        using var kanbanB = await fixture.SendAsync("/Kanban", 2, null, Cookies(workspaceCookie, projectCookie));
        var kanbanHtml = await kanbanB.Content.ReadAsStringAsync();
        Assert.Contains("value=\"30\" selected", kanbanHtml);

        await using var verifyScope = fixture.App.Services.CreateAsyncScope();
        var accessor = verifyScope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        var httpContext = new DefaultHttpContext();
        httpContext.User = new System.Security.Claims.ClaimsPrincipal(
            new System.Security.Claims.ClaimsIdentity(
                [new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.NameIdentifier, "2")],
                "Fixture"));
        httpContext.Request.Headers.Cookie = Cookies(workspaceCookie, projectCookie);
        accessor.HttpContext = httpContext;
        var selection = verifyScope.ServiceProvider.GetRequiredService<ProjectSelectionService>();
        Assert.Equal(30, await selection.GetSelectedProjectIdAsync(10, [10, 30]));
        Assert.Null(await selection.GetSelectedProjectIdAsync(20, [20]));
    }

    [Fact]
    public async Task KanbanIgnoresAnInaccessibleProjectId()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(2, SystemRoles.User);
        var workspaceCookie = await fixture.IssueWorkspaceCookieAsync(10, 2);

        using var response = await fixture.SendAsync("/Kanban?projectId=20", 2, null, workspaceCookie);

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("value=\"10\" selected", html);
        Assert.DoesNotContain("Other project", html);
    }

    private static string ProjectCookie(HttpResponseMessage response) =>
        response.Headers.GetValues("Set-Cookie")
            .Single(value => value.StartsWith("SelectedProject=", StringComparison.Ordinal))
            .Split(';')[0];

    private static string Cookies(params string[] cookies) => string.Join("; ", cookies);
}
