using System.Net;

namespace TaskFlow.Collaboration.Tests;

public sealed class NavigationUiTests
{
    [Fact]
    public async Task TaskAndProjectNamesKeepTheirRoutesAndSidebarHidesRequestedItems()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();

        using var tasks = await fixture.SendAsync("/Tasks?workspaceId=10");
        Assert.Equal(HttpStatusCode.OK, tasks.StatusCode);
        var taskHtml = await tasks.Content.ReadAsStringAsync();
        Assert.Contains("class=\"task-list-link\"", taskHtml);
        Assert.Contains("href=\"/Task/Details/1\"", taskHtml);
        AssertSidebarItemsRemoved(taskHtml);

        using var projects = await fixture.SendAsync("/Project?workspaceId=10");
        Assert.Equal(HttpStatusCode.OK, projects.StatusCode);
        var projectHtml = await projects.Content.ReadAsStringAsync();
        Assert.Contains("class=\"project-list-name\"", projectHtml);
        Assert.Contains("href=\"/Project/Details/10\"", projectHtml);
        AssertSidebarItemsRemoved(projectHtml);
    }

    private static void AssertSidebarItemsRemoved(string html)
    {
        var sidebar = html.Split("<aside class=\"tf-sidebar\"", 2)[1].Split("</aside>", 2)[0];
        Assert.DoesNotContain("Calendar", sidebar);
        Assert.DoesNotContain("Reports", sidebar);
        Assert.DoesNotContain("Settings", sidebar);
        Assert.Contains("Dashboard", sidebar);
        Assert.Contains("Projects", sidebar);
        Assert.Contains("Kanban", sidebar);
    }
}
