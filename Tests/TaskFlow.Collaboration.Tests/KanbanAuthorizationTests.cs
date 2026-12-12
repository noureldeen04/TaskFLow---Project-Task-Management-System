using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow.Collaboration.Tests;

public sealed class KanbanAuthorizationTests
{
    private const string Board = "/Kanban?projectId=10&boardId=10";
    private const string FormPage = "/WorkSpace/Details/10";

    private static readonly string[] ManagementActions =
    [
        "CreateBoard", "CreateColumn", "UpdateBoard", "CreateLabel", "CreateCustomField", "RenameColumn",
        "ReorderColumn", "DeleteColumn", "ToggleColumn", "ToggleBoard", "DeleteBoard", "DeleteLabel", "DeleteCustomField"
    ];

    // Controls that only Admin and the workspace's Owner may see.
    private static readonly string[] ManagementControls =
        ["Create board", "Add label", "Add field", "Save board", "Add column", "Delete board", "/Kanban/RenameColumn"];

    private static Dictionary<string, string> ManagementFields() => new()
    {
        ["projectId"] = "10", ["boardId"] = "10", ["columnId"] = "10", ["title"] = "Changed", ["description"] = "",
        ["status"] = "0", ["name"] = "Changed", ["color"] = "#000000", ["type"] = "0", ["direction"] = "1"
    };

    private static async Task AddSecondColumnAsync(CollaborationFixture fixture)
    {
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        db.BoardColumns.Add(new BoardColumn { Id = 11, BoardId = 10, Title = "Done", Order = 1 });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task UserCanViewAndMoveTasksButCannotManageTheBoard()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(2, SystemRoles.User);
        await AddSecondColumnAsync(fixture);

        using var page = await fixture.SendAsync(Board);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains("Active fixture", html);
        Assert.Contains("draggable=\"true\"", html);
        Assert.All(ManagementControls, control => Assert.DoesNotContain(control, html));

        using var move = await fixture.PostAsync("/Kanban/MoveTask", new()
        {
            ["taskId"] = "1", ["columnId"] = "11", ["destinationPosition"] = "0",
            ["projectId"] = "10", ["boardId"] = "10", ["sourceColumnId"] = "10"
        }, formPage: Board);
        Assert.Equal(HttpStatusCode.OK, move.StatusCode);

        foreach (var action in ManagementActions)
        {
            using var response = await fixture.PostAsync($"/Kanban/{action}", ManagementFields(), formPage: Board);
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{action} returned {(int)response.StatusCode}.");
        }

        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        Assert.Equal(11, (await db.Tasks.FindAsync(1))!.BoardColumnId);
        Assert.Equal(new[] { 10, 11 }, await db.BoardColumns.Where(c => c.BoardId == 10).OrderBy(c => c.Id).Select(c => c.Id).ToArrayAsync());
        Assert.Equal("To do", (await db.BoardColumns.FindAsync(10))!.Title);
        var board = await db.Boards.SingleAsync(b => b.Id == 10);
        Assert.Equal("First board", board.Title);
        Assert.False(board.IsArchived);
        Assert.Equal(2, await db.Boards.CountAsync());
    }

    [Theory]
    [InlineData(1, false)] // Owner of workspace 10.
    [InlineData(3, true)]  // Admin who is a member of workspace 10.
    public async Task AdminAndWorkspaceOwnerHaveFullAccess(int userId, bool isAdmin)
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        if (isAdmin) await fixture.AssignRoleAsync(userId, SystemRoles.Admin);
        var selection = await fixture.IssueWorkspaceCookieAsync(10, userId);

        using var page = await fixture.SendAsync(Board, userId, null, selection);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync();
        Assert.All(ManagementControls, control => Assert.Contains(control, html));

        using var create = await fixture.PostAsync("/Kanban/CreateColumn", ManagementFields(), userId, FormPage, selectedWorkspaceId: 10);
        Assert.Equal(HttpStatusCode.Redirect, create.StatusCode);
        using var rename = await fixture.PostAsync("/Kanban/UpdateBoard", ManagementFields(), userId, FormPage, selectedWorkspaceId: 10);
        Assert.Equal(HttpStatusCode.Redirect, rename.StatusCode);

        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        Assert.Equal(2, await db.BoardColumns.CountAsync(c => c.BoardId == 10));
        Assert.Equal("Changed", (await db.Boards.FindAsync(10))!.Title);
    }

    [Fact]
    public async Task OwnerOfAnotherWorkspaceIsTreatedAsUserInWorkspaceTheyOnlyJoined()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(2, SystemRoles.User);
        await fixture.TransferOwnershipAsync(20, 2); // User 2 now holds Owner, but is only a member of workspace 10.

        using var page = await fixture.SendAsync(Board, 2, null, await fixture.IssueWorkspaceCookieAsync(10, 2));
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync();
        Assert.All(ManagementControls, control => Assert.DoesNotContain(control, html));

        using var create = await fixture.PostAsync("/Kanban/CreateColumn", ManagementFields(), 2, FormPage, selectedWorkspaceId: 10);
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<WorkFlowContext>().BoardColumns.CountAsync(c => c.BoardId == 10));
    }
}
