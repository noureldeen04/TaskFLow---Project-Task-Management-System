using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow.Collaboration.Tests;

public sealed class ProfileTests
{
    private const string Profile = "/Profile";

    private static async Task<string> ProfileHtmlAsync(CollaborationFixture fixture, int userId)
    {
        using var page = await fixture.SendAsync(Profile, userId);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        return await page.Content.ReadAsStringAsync();
    }

    [Fact]
    public async Task NavbarAvatarLinksToAProfileWithTheUsersDetails()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(2, SystemRoles.User);
        await using (var scope = fixture.App.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
            db.TaskAssignees.Add(new TaskAssignee { TaskId = 1, UserId = 2, AssignedAt = DateTime.UtcNow });
            db.TimeEntries.Add(new TimeEntry { TaskId = 1, UserId = 2, StartTime = DateTime.UtcNow.AddHours(-3), EndTime = DateTime.UtcNow.AddHours(-1.5) });
            await db.SaveChangesAsync();
        }

        using var dashboard = await fixture.SendAsync("/Dashboard");
        Assert.Contains("href=\"/Profile\"", await dashboard.Content.ReadAsStringAsync());

        var html = await ProfileHtmlAsync(fixture, 2);
        Assert.Contains("Task Member", html);
        Assert.Contains("member@example.invalid", html);
        Assert.Contains("First workspace", html);
        Assert.Contains(">User</span>", html);
        Assert.Contains("1.50 hours", html);
        Assert.Contains("Delete my account", html);
    }

    [Theory]
    [InlineData(1, null)]                // Owns workspace 10 (Owner role).
    [InlineData(3, SystemRoles.Admin)]   // Admin.
    public async Task AdminsAndOwnersCannotDeleteTheirAccount(int userId, string? role)
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        if (role is not null) await fixture.AssignRoleAsync(userId, role);
        if (userId == 1) await fixture.AssignRoleAsync(1, SystemRoles.User); // Owners also hold User.

        Assert.DoesNotContain("Delete my account", await ProfileHtmlAsync(fixture, userId));
        using var response = await fixture.PostAsync("/Profile/DeleteAccount", new() { ["confirmation"] = "DELETE" }, userId, Profile);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        await using var scope = fixture.App.Services.CreateAsyncScope();
        var user = await scope.ServiceProvider.GetRequiredService<WorkFlowContext>().Users.FindAsync(userId);
        Assert.NotEqual(AccountDeletionService.DeletedUserName, user!.FullName);
    }

    [Fact]
    public async Task DeletionNeedsTheConfirmationWord()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(2, SystemRoles.User);

        using var response = await fixture.PostAsync("/Profile/DeleteAccount", new() { ["confirmation"] = "delete" }, formPage: Profile);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/Profile#delete-account", response.Headers.Location?.OriginalString);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        Assert.Equal("Task Member", (await scope.ServiceProvider.GetRequiredService<WorkFlowContext>().Users.FindAsync(2))!.FullName);
    }

    [Fact]
    public async Task DeletingAnAccountAnonymizesItAndKeepsTheTeamsHistory()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(2, SystemRoles.User);
        await using (var scope = fixture.App.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
            db.TaskAssignees.Add(new TaskAssignee { TaskId = 1, UserId = 2, AssignedAt = DateTime.UtcNow });
            db.TimeEntries.Add(new TimeEntry { TaskId = 1, UserId = 2, StartTime = DateTime.UtcNow.AddMinutes(-30) }); // Running timer.
            await db.SaveChangesAsync();
        }

        using var response = await fixture.PostAsync("/Profile/DeleteAccount", new() { ["confirmation"] = "DELETE" }, formPage: Profile);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/Profile/AccountDeleted", response.Headers.Location?.OriginalString);

        await using var check = fixture.App.Services.CreateAsyncScope();
        var context = check.ServiceProvider.GetRequiredService<WorkFlowContext>();
        var users = check.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = await context.Users.AsNoTracking().SingleAsync(item => item.Id == 2);
        Assert.Equal(AccountDeletionService.DeletedUserName, user.FullName);
        Assert.Equal("deleted-2@deleted.invalid", user.Email);
        Assert.Null(user.PasswordHash);
        Assert.Null(user.WorkspaceId);
        Assert.Equal(DateTimeOffset.MaxValue, user.LockoutEnd);
        Assert.Null(await users.FindByEmailAsync("member@example.invalid"));
        Assert.Empty(await context.UserRoles.Where(role => role.UserId == 2).ToListAsync());
        Assert.Empty(await context.TaskAssignees.Where(link => link.UserId == 2).ToListAsync());

        // The team's history stays: the comment and the (now stopped) time entry remain.
        Assert.True(await context.Comments.AnyAsync(comment => comment.Id == 1 && comment.UserId == 2));
        Assert.NotNull((await context.TimeEntries.SingleAsync(entry => entry.UserId == 2)).EndTime);
        Assert.True(await context.ActivityLogs.AnyAsync(log => log.Description.Contains("deleted their account")));

        using var deleted = await fixture.SendAsync("/Profile/AccountDeleted", userId: null);
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
    }
}
