using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow.Collaboration.Tests;

public sealed class DiscussionTests
{
    [Fact]
    public async Task OwnCommentCanBeAddedEditedAndDeleted()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        using var initial = await fixture.SendAsync("/Task/Details/1");
        Assert.Contains("Literal &lt;b&gt;old text&lt;/b&gt;", await initial.Content.ReadAsStringAsync());
        var fields = new Dictionary<string, string> { ["taskId"] = "1", ["content"] = "New comment" };
        using var added = await fixture.PostAsync("/Task/AddComment", fields);
        Assert.Equal(HttpStatusCode.Redirect, added.StatusCode);

        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        var id = await db.Comments.Where(comment => comment.Content == "New comment").Select(comment => comment.Id).SingleAsync();
        fields["commentId"] = id.ToString();
        fields["content"] = "Edited comment";
        using var edited = await fixture.PostAsync("/Task/EditComment", fields);
        Assert.Equal(HttpStatusCode.Redirect, edited.StatusCode);
        var revised = await db.Comments.AsNoTracking().SingleAsync(comment => comment.Id == id);
        Assert.Equal("Edited comment", revised.Content);
        Assert.NotNull(revised.UpdatedAt);
        using var deleted = await fixture.PostAsync("/Task/DeleteComment", fields);
        Assert.Equal(HttpStatusCode.Redirect, deleted.StatusCode);
        Assert.False(await db.Comments.AnyAsync(comment => comment.Id == id));
    }

    [Fact]
    public async Task RichReplyRendersAndSendsOneNotificationPerEligibleRecipient()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        var fields = new Dictionary<string, string>
        {
            ["taskId"] = "1", ["commentId"] = "1", ["isRichText"] = "true",
            ["content"] = "<p><strong>Thanks</strong> <span data-mention-id='2'>Display</span> <span data-mention-id='2'>Again</span> <span data-mention-id='3'>Admin</span> <span data-mention-id='4'>Outside</span> <span data-mention-id='5'>Self</span></p>"
        };
        using var added = await fixture.PostAsync("/Task/AddReply", fields, userId: 5);
        Assert.Equal(HttpStatusCode.Redirect, added.StatusCode);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        var reply = await db.CommentReplies.AsNoTracking().SingleAsync();
        Assert.DoesNotContain("data-mention-id=\"4\"", reply.Content);
        using var details = await fixture.SendAsync("/Task/Details/1");
        var html = await details.Content.ReadAsStringAsync();
        Assert.Contains($"id=\"reply-{reply.Id}\"", html);
        Assert.Contains("Second Member", html);
        Assert.Contains("<strong>Thanks</strong>", html);

        var notifications = await db.Notifications.AsNoTracking().OrderBy(item => item.UserId).ToListAsync();
        Assert.Equal([2, 3], notifications.Select(item => item.UserId));
        Assert.All(notifications, item =>
        {
            Assert.Equal(10, item.WorkspaceId);
            Assert.False(item.IsRead);
            Assert.Equal($"/Task/Details/1#reply-{reply.Id}", item.RelatedUrl);
        });
        // The inbox links through /Notifications/Open (which marks the item read) and then redirects to the reply.
        var inboxNotification = notifications.Single(item => item.UserId == 2);
        using var inbox = await fixture.SendAsync("/Notifications");
        Assert.Contains($"/Notifications/Open/{inboxNotification.Id}", await inbox.Content.ReadAsStringAsync());
        using var opened = await fixture.SendAsync($"/Notifications/Open/{inboxNotification.Id}");
        Assert.Equal(HttpStatusCode.Redirect, opened.StatusCode);
        Assert.Equal($"/Task/Details/1#reply-{reply.Id}", opened.Headers.Location?.OriginalString);

        fields["replyId"] = reply.Id.ToString();
        fields["content"] = fields["content"].Replace("Thanks", "Updated");
        using var edited = await fixture.PostAsync("/Task/EditReply", fields, userId: 5);
        Assert.Equal(HttpStatusCode.Redirect, edited.StatusCode);
        Assert.NotNull(await db.CommentReplies.Select(item => item.UpdatedAt).SingleAsync());
        Assert.Equal(2, await db.Notifications.CountAsync());
        using var denied = await fixture.PostAsync("/Task/DeleteReply", fields);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        await fixture.AssignRoleAsync(3, SystemRoles.Admin);
        using var deleted = await fixture.PostAsync("/Task/DeleteReply", fields, userId: 3);
        Assert.Equal(HttpStatusCode.Redirect, deleted.StatusCode);
        Assert.False(await db.CommentReplies.AnyAsync());
    }

    [Fact]
    public async Task DiscussionRejectsInvalidRelationshipsAndEnforcesAccess()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        using var anonymous = await fixture.SendAsync("/Task/MentionMembers?taskId=1", userId: null);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using var members = await fixture.SendAsync("/Task/MentionMembers?taskId=1&query=Member");
        var json = await members.Content.ReadAsStringAsync();
        Assert.Contains("Second Member", json);
        Assert.DoesNotContain("Outside Member", json);
        using var outside = await fixture.SendAsync("/Task/MentionMembers?taskId=3");
        Assert.Equal(HttpStatusCode.NotFound, outside.StatusCode);
        using var wrongParent = await fixture.PostAsync("/Task/AddReply",
            new() { ["taskId"] = "1", ["commentId"] = "2", ["content"] = "Wrong parent" });
        Assert.Equal(HttpStatusCode.NotFound, wrongParent.StatusCode);
        using var archived = await fixture.PostAsync("/Task/AddComment", new() { ["taskId"] = "2", ["content"] = "Archived" });
        Assert.Equal(HttpStatusCode.NotFound, archived.StatusCode);
        using var forbidden = await fixture.PostAsync("/Task/EditComment",
            new() { ["taskId"] = "1", ["commentId"] = "1", ["content"] = "Wrong author" }, userId: 3);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        using var missingToken = await fixture.SendAsync("/Task/AddComment", body: new FormUrlEncodedContent(
            new Dictionary<string, string> { ["taskId"] = "1", ["content"] = "Missing token" }));
        Assert.Equal(HttpStatusCode.BadRequest, missingToken.StatusCode);
    }

    [Fact]
    public async Task RichTextPreservesAllowedFormattingAndEnforcesTheStorageLimit()
    {
        var service = new DiscussionContent();
        var stored = await service.PrepareAsync("<p><strong>Bold</strong><u>Underline</u><em>Italic</em><code>Code</code>" +
            "<a href='https://example.invalid/' onclick=''>Link</a><a href='data:text/plain,example'>Unsafe</a>" +
            "<script type='text/plain'>Discard</script><ol><li>One</p>", true, _ => Task.FromResult(new Dictionary<int, string>()));
        Assert.NotNull(stored);
        var html = service.DisplayHtml(stored);
        Assert.Contains("<strong>Bold</strong>", html);
        Assert.Contains("<u>Underline</u>", html);
        Assert.Contains("<em>Italic</em>", html);
        Assert.Contains("<code>Code</code>", html);
        Assert.Contains("href=\"https://example.invalid/\"", html);
        Assert.Contains("<ol>", html);
        Assert.DoesNotContain("onclick", html);
        Assert.DoesNotContain("data:text", html);
        Assert.DoesNotContain("<script", html);
        Assert.Null(await service.PrepareAsync("<p>" + new string('x', 4000) + "</p>", true,
            _ => Task.FromResult(new Dictionary<int, string>())));
    }
}
