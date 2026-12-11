using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Models.Enums;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow.Collaboration.Tests;

public sealed class TaskAuthorizationTests
{
    private const string Details = "/Task/Details/1";

    // Markup that only Admin and the workspace's Owner may see on a task's page.
    private static readonly string[] ManagementControls =
    [
        "Copy or move to another project", "href=\"/Task/Edit/1\"", "action=\"/Task/Archive\"", "action=\"/Task/Delete\"",
        "action=\"/Task/CopyTask\"", "action=\"/Task/MoveProject\"", "action=\"/Task/DeleteSubtask\"",
        "action=\"/Task/SetCustomField\""
    ];

    private static async Task SeedChecklistAndFieldAsync(CollaborationFixture fixture)
    {
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        db.SubTasks.AddRange(new SubTask { Id = 1, TaskId = 1, Title = "First item", Position = 0, CreatedAt = DateTime.UtcNow },
            new SubTask { Id = 2, TaskId = 1, Title = "Second item", Position = 1, CreatedAt = DateTime.UtcNow });
        db.CustomFields.Add(new CustomField { Id = 1, ProjectId = 10, Name = "Customer", DataType = CustomFieldType.Text });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task UserCanUseChecklistCommentsAndAttachmentsButNothingElse()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(2, SystemRoles.User);
        await SeedChecklistAndFieldAsync(fixture);

        using var page = await fixture.SendAsync(Details);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync();
        Assert.All(ManagementControls, control => Assert.DoesNotContain(control, html));
        Assert.Contains("action=\"/Task/AddSubtask\"", html);
        Assert.Contains("action=\"/Task/UpdateSubtask\"", html);
        Assert.Contains("action=\"/Task/UploadAttachment\"", html);
        Assert.Contains("Customer", html); // Custom field values stay visible, read-only.

        // Allowed: checklist add/edit/tick/reorder, comments and uploads.
        foreach (var (path, fields) in new (string, Dictionary<string, string>)[]
                 {
                     ("/Task/AddSubtask", new() { ["taskId"] = "1", ["title"] = "Added by user" }),
                     ("/Task/UpdateSubtask", new() { ["taskId"] = "1", ["subtaskId"] = "1", ["title"] = "Edited by user" }),
                     ("/Task/ToggleSubtask", new() { ["id"] = "1", ["taskId"] = "1" }),
                     ("/Task/ReorderSubtask", new() { ["taskId"] = "1", ["subtaskId"] = "2", ["destinationPosition"] = "0" }),
                     ("/Task/AddComment", new() { ["taskId"] = "1", ["content"] = "User comment" })
                 })
        {
            using var response = await fixture.PostAsync(path, fields);
            Assert.True(response.StatusCode == HttpStatusCode.Redirect, $"{path} returned {(int)response.StatusCode}.");
        }
        using var upload = new MultipartFormDataContent { { new StringContent("1"), "taskId" } };
        var file = new ByteArrayContent(Encoding.UTF8.GetBytes("Meeting minutes"));
        file.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        upload.Add(file, "file", "notes.txt");
        using var uploaded = await fixture.UploadAsync(upload);
        Assert.Equal(HttpStatusCode.Redirect, uploaded.StatusCode);

        // Denied: editing, deleting, archiving, copying/moving, custom fields and deleting checklist items.
        using var createForm = await fixture.SendAsync("/Task/Create?projectId=10");
        Assert.Equal(HttpStatusCode.Forbidden, createForm.StatusCode);
        using var editForm = await fixture.SendAsync("/Task/Edit/1");
        Assert.Equal(HttpStatusCode.Forbidden, editForm.StatusCode);
        foreach (var (path, fields) in new (string, Dictionary<string, string>)[]
                 {
                     ("/Task/Create", new() { ["projectId"] = "10", ["boardColumnId"] = "10", ["title"] = "New", ["priority"] = "0" }),
                     ("/Task/Edit/1", new() { ["id"] = "1", ["projectId"] = "10", ["boardColumnId"] = "10", ["title"] = "Renamed", ["priority"] = "0" }),
                     ("/Task/Delete/1", new()),
                     ("/Task/Archive", new() { ["id"] = "1", ["projectId"] = "10" }),
                     ("/Task/Restore", new() { ["id"] = "2", ["projectId"] = "10" }),
                     ("/Task/MoveProject", new() { ["id"] = "1", ["projectId"] = "20", ["columnId"] = "20" }),
                     ("/Task/CopyTask", new() { ["id"] = "1", ["projectId"] = "20", ["columnId"] = "20" }),
                     ("/Task/SetCustomField", new() { ["taskId"] = "1", ["fieldId"] = "1", ["value"] = "Changed" }),
                     ("/Task/DeleteSubtask", new() { ["taskId"] = "1", ["subtaskId"] = "1" })
                 })
        {
            using var response = await fixture.PostAsync(path, fields);
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{path} returned {(int)response.StatusCode}.");
        }

        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        var task = await db.Tasks.AsNoTracking().SingleAsync(item => item.Id == 1);
        Assert.Equal("Active fixture", task.Title);
        Assert.False(task.IsArchived);
        Assert.Equal(10, task.ProjectId);
        Assert.True((await db.Tasks.FindAsync(2))!.IsArchived);
        Assert.Equal(3, await db.Tasks.CountAsync());
        Assert.Empty(await db.TaskCustomFieldValues.ToListAsync());
        var checklist = await db.SubTasks.Where(item => item.TaskId == 1).OrderBy(item => item.Position).ToListAsync();
        Assert.Equal(new[] { "Second item", "Edited by user", "Added by user" }, checklist.Select(item => item.Title));
        Assert.True(checklist.Single(item => item.Id == 1).IsCompleted);
        Assert.True(await db.Comments.AnyAsync(comment => comment.TaskId == 1 && comment.UserId == 2 && comment.Content.Contains("User comment")));
        Assert.True(await db.Attachments.AnyAsync(attachment => attachment.TaskId == 1 && attachment.UploadedByUserId == 2));
    }

    [Theory]
    [InlineData(1, false)] // Owner of workspace 10.
    [InlineData(3, true)]  // Admin who is a member of workspace 10.
    public async Task AdminAndWorkspaceOwnerHaveFullAccess(int userId, bool isAdmin)
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        if (isAdmin) await fixture.AssignRoleAsync(userId, SystemRoles.Admin);
        await SeedChecklistAndFieldAsync(fixture);
        var selection = await fixture.IssueWorkspaceCookieAsync(10, userId);

        using var page = await fixture.SendAsync(Details, userId, null, selection);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync();
        Assert.All(ManagementControls, control => Assert.Contains(control, html));
        using var editForm = await fixture.SendAsync("/Task/Edit/1", userId, null, selection);
        Assert.Equal(HttpStatusCode.OK, editForm.StatusCode);

        using var deleteItem = await fixture.PostAsync("/Task/DeleteSubtask", new() { ["taskId"] = "1", ["subtaskId"] = "1" },
            userId, Details, selectedWorkspaceId: 10);
        Assert.Equal(HttpStatusCode.Redirect, deleteItem.StatusCode);
        using var field = await fixture.PostAsync("/Task/SetCustomField", new() { ["taskId"] = "1", ["fieldId"] = "1", ["value"] = "Acme" },
            userId, Details, selectedWorkspaceId: 10);
        Assert.Equal(HttpStatusCode.Redirect, field.StatusCode);
        using var archive = await fixture.PostAsync("/Task/Archive", new() { ["id"] = "1", ["projectId"] = "10" },
            userId, Details, selectedWorkspaceId: 10);
        Assert.Equal(HttpStatusCode.Redirect, archive.StatusCode);

        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        Assert.False(await db.SubTasks.AnyAsync(item => item.Id == 1));
        Assert.Equal("Acme", (await db.TaskCustomFieldValues.SingleAsync()).Value);
        Assert.True((await db.Tasks.FindAsync(1))!.IsArchived);
    }

    [Fact]
    public async Task TaskListHidesCreateAndArchivedTasksFromUsers()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(2, SystemRoles.User);

        using var list = await fixture.SendAsync("/Tasks");
        var listHtml = await list.Content.ReadAsStringAsync();
        Assert.DoesNotContain("href=\"/Task/Create\"", listHtml);
        Assert.DoesNotContain("href=\"/Tasks/Archived\"", listHtml);
        Assert.DoesNotContain("Archived fixture", listHtml);
        using var archived = await fixture.SendAsync("/Tasks/Archived");
        Assert.Equal(HttpStatusCode.Forbidden, archived.StatusCode);

        var selection = await fixture.IssueWorkspaceCookieAsync(10, 1);
        using var ownerList = await fixture.SendAsync("/Tasks", 1, null, selection);
        var ownerListHtml = await ownerList.Content.ReadAsStringAsync();
        Assert.Contains("href=\"/Task/Create\"", ownerListHtml);
        Assert.Contains("href=\"/Tasks/Archived\"", ownerListHtml);
        using var ownerArchived = await fixture.SendAsync("/Tasks/Archived", 1, null, selection);
        var ownerArchivedHtml = await ownerArchived.Content.ReadAsStringAsync();
        Assert.Contains("Archived fixture", ownerArchivedHtml);
        Assert.Contains("action=\"/Task/Restore\"", ownerArchivedHtml);
    }

    [Fact]
    public async Task UsersCannotOpenArchivedTasksOrTheirAttachments()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(2, SystemRoles.User);
        var selection = await fixture.IssueWorkspaceCookieAsync(10, 1);

        // User 2 uploads to the active task 1; then the owner archives it.
        using var upload = new MultipartFormDataContent { { new StringContent("1"), "taskId" } };
        var file = new ByteArrayContent(Encoding.UTF8.GetBytes("Meeting minutes"));
        file.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        upload.Add(file, "file", "notes.txt");
        using var uploaded = await fixture.UploadAsync(upload);
        Assert.Equal(HttpStatusCode.Redirect, uploaded.StatusCode);
        using var archive = await fixture.PostAsync("/Task/Archive", new() { ["id"] = "1", ["projectId"] = "10" },
            1, "/WorkSpace/Details/10", selectedWorkspaceId: 10);
        Assert.Equal(HttpStatusCode.Redirect, archive.StatusCode);

        await using var scope = fixture.App.Services.CreateAsyncScope();
        var attachmentId = (await scope.ServiceProvider.GetRequiredService<WorkFlowContext>().Attachments.SingleAsync()).Id;
        var download = $"/Task/DownloadAttachment?taskId=1&attachmentId={attachmentId}";

        foreach (var path in new[] { "/Task/Details/1", "/Task/Details/2", download })
        {
            using var response = await fixture.SendAsync(path);
            Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{path} returned {(int)response.StatusCode}.");
        }

        using var ownerDetails = await fixture.SendAsync("/Task/Details/1", 1, null, selection);
        Assert.Equal(HttpStatusCode.OK, ownerDetails.StatusCode);
        Assert.Contains("Restore task", await ownerDetails.Content.ReadAsStringAsync());
        using var ownerDownload = await fixture.SendAsync(download, 1, null, selection);
        Assert.Equal(HttpStatusCode.OK, ownerDownload.StatusCode);
        Assert.Equal("Meeting minutes", await ownerDownload.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task OwnerOfAnotherWorkspaceIsTreatedAsUserInWorkspaceTheyOnlyJoined()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(2, SystemRoles.User);
        await fixture.TransferOwnershipAsync(20, 2); // User 2 now holds Owner, but is only a member of workspace 10.

        using var page = await fixture.SendAsync(Details, 2, null, await fixture.IssueWorkspaceCookieAsync(10, 2));
        var html = await page.Content.ReadAsStringAsync();
        Assert.All(ManagementControls, control => Assert.DoesNotContain(control, html));
        using var archive = await fixture.PostAsync("/Task/Archive", new() { ["id"] = "1", ["projectId"] = "10" },
            2, Details, selectedWorkspaceId: 10);
        Assert.Equal(HttpStatusCode.Forbidden, archive.StatusCode);
    }
}
