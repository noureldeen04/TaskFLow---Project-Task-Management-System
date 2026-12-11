using System.Net;
using System.Text.RegularExpressions;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow.Collaboration.Tests;

public sealed class TaskCollaborationRegressionTests
{
    [Fact]
    public async Task ExistingTaskEditPreservesDiscussionAndOtherTaskViewsLoad()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(2, SystemRoles.Admin); // Editing a task needs Admin or the workspace Owner.
        // The edit form carries a concurrency token; post it back the way a browser would.
        using var form = await fixture.SendAsync("/Task/Edit/1");
        var concurrencyToken = Regex.Match(await form.Content.ReadAsStringAsync(),
            "name=\"ConcurrencyToken\"[^>]*value=\"([^\"]*)\"").Groups[1].Value;
        Assert.NotEmpty(concurrencyToken);
        using var edit = await fixture.PostAsync("/Task/Edit/1", new()
        {
            ["id"] = "1", ["projectId"] = "10", ["boardColumnId"] = "10",
            ["title"] = "Renamed fixture", ["priority"] = "0",
            ["ConcurrencyToken"] = WebUtility.HtmlDecode(concurrencyToken)
        }, formPage: "/Task/Edit/1");
        Assert.Equal(HttpStatusCode.Redirect, edit.StatusCode);
        using var details = await fixture.SendAsync("/Task/Details/1");
        var html = await details.Content.ReadAsStringAsync();
        Assert.Contains("Renamed fixture", html);
        Assert.Contains("Literal &lt;b&gt;old text&lt;/b&gt;", html);

        using var kanban = await fixture.SendAsync("/Kanban?projectId=10");
        Assert.Equal(HttpStatusCode.OK, kanban.StatusCode);
        Assert.Contains("Renamed fixture", await kanban.Content.ReadAsStringAsync());
        using var timeline = await fixture.SendAsync("/Gantt/Index/10");
        Assert.Equal(HttpStatusCode.OK, timeline.StatusCode);
        Assert.Contains("Renamed fixture", await timeline.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ArchivedDetailsStayReadOnlyAndWorkspaceSelectionRemainsScoped()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(3, SystemRoles.Admin); // Only Admin and the workspace Owner can open archived tasks.
        using var details = await fixture.SendAsync("/Task/Details/2", userId: 3);
        var html = await details.Content.ReadAsStringAsync();
        Assert.Contains("Archived fixture", html);
        Assert.DoesNotContain("/Task/AddComment", html);
        Assert.DoesNotContain("/Task/UploadAttachment", html);

        using var ownWorkspace = await fixture.PostAsync("/WorkSpace/MyWorkspace", []);
        Assert.Equal(HttpStatusCode.Redirect, ownWorkspace.StatusCode);
        Assert.Equal("/WorkSpace/Details/10", ownWorkspace.Headers.Location?.OriginalString);
        using var otherWorkspace = await fixture.PostAsync("/WorkSpace/Select/20", []);
        Assert.Equal(HttpStatusCode.Forbidden, otherWorkspace.StatusCode);
    }
}
