using System.Net;

namespace TaskFlow.Collaboration.Tests;

public sealed class TaskCollaborationRegressionTests
{
    [Fact]
    public async Task ExistingTaskEditPreservesDiscussionAndOtherTaskViewsLoad()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        using var edit = await fixture.PostAsync("/Task/Edit/1", new()
        {
            ["id"] = "1", ["projectId"] = "10", ["boardColumnId"] = "10",
            ["title"] = "Renamed fixture", ["priority"] = "0"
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
        using var details = await fixture.SendAsync("/Task/Details/2");
        var html = await details.Content.ReadAsStringAsync();
        Assert.Contains("Archived fixture", html);
        Assert.DoesNotContain("/Task/AddComment", html);
        Assert.DoesNotContain("/Task/UploadAttachment", html);

        using var ownWorkspace = await fixture.PostAsync("/WorkSpace/Select/10", []);
        Assert.Equal(HttpStatusCode.Redirect, ownWorkspace.StatusCode);
        Assert.Contains(ownWorkspace.Headers.GetValues("Set-Cookie"), value => value.StartsWith("SelectedWorkspaceId=10;"));
        using var otherWorkspace = await fixture.PostAsync("/WorkSpace/Select/20", []);
        Assert.Equal(HttpStatusCode.NotFound, otherWorkspace.StatusCode);
    }
}
