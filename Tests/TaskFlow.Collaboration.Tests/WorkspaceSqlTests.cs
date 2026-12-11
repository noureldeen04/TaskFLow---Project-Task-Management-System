using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Models.Enums;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow.Collaboration.Tests;

public sealed class WorkspaceSqlTests
{
    [WorkspaceSqlFact]
    public async Task NonAdminOwnerCanDeleteTheirWorkspaceAndExistingCleanupRuns()
    {
        await using var fixture = await CollaborationFixture.CreateAsync(sqlConnection: WorkspaceSqlFactAttribute.Connection);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        await using var data = new WorkspaceData(db);
        await data.SeedAsync(manager);
        var workspaceId = data.Workspace.Id;
        var project = new Project { Name = "Workspace deletion fixture", WorkspaceId = workspaceId, CreatedByUserId = data.Owner.Id };
        var board = new Board { Title = "Fixture board", Project = project };
        var column = new BoardColumn { Title = "Fixture column", Board = board };
        var task = new AllTask { Title = "Fixture task", projects = project, BoardColumn = column, CreatedByUserId = data.Owner.Id };
        db.Add(task);
        await db.SaveChangesAsync();
        data.TaskId = task.Id;

        using var result = await fixture.PostAsync("/WorkSpace/DeleteConfirmed", new() { ["id"] = workspaceId.ToString() },
            data.Owner.Id, $"/WorkSpace/Details/{workspaceId}", selectedWorkspaceId: workspaceId);
        Assert.Equal("/WorkSpace", result.Headers.Location?.OriginalString);
        Assert.Contains(result.Headers.GetValues("Set-Cookie"), cookie => cookie.StartsWith("SelectedWorkspaceId=;"));
        Assert.False(await db.WorkSpaces.AnyAsync(workspace => workspace.Id == workspaceId));
        Assert.False(await db.Projects.AnyAsync(item => item.Id == project.Id));
        Assert.False(await db.Tasks.AnyAsync(item => item.Id == task.Id));
        await db.Entry(data.Owner).ReloadAsync();
        await db.Entry(data.Member).ReloadAsync();
        Assert.Null(data.Owner.WorkspaceId);
        Assert.Null(data.Member.WorkspaceId);
        Assert.Equal(new[] { SystemRoles.User }, await manager.GetRolesAsync(data.Member));
        Assert.True(await db.ActivityLogs.AnyAsync(log => log.EntityType == ActivityEntityType.Workspace &&
            log.ActionType == ActivityActionType.Deleted && log.EntityId == workspaceId && log.UserId == data.Owner.Id));
    }

    [WorkspaceSqlFact]
    public async Task FailedSecondRoleWriteRollsBackDemotionAndKeepsWorkspaceRelationships()
    {
        var reject = new RejectSecondRoleValidation();
        await using var fixture = await CollaborationFixture.CreateAsync(sqlConnection: WorkspaceSqlFactAttribute.Connection,
            configureServices: services => services.AddSingleton<IUserValidator<User>>(reject));
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        await using var data = new WorkspaceData(db);
        await data.SeedAsync(manager);
        reject.UserId = data.Member.Id;
        var workspaceId = data.Workspace.Id;
        using var result = await fixture.PostAsync("/WorkSpace/DemoteMember",
            new() { ["workspaceId"] = workspaceId.ToString(), ["userId"] = data.Member.Id.ToString() },
            data.Owner.Id, $"/WorkSpace/Settings/{workspaceId}");
        Assert.Equal(HttpStatusCode.Redirect, result.StatusCode);
        Assert.Equal(2, reject.Calls);

        var cookie = Assert.Single(result.Headers.GetValues("Set-Cookie"), value => value.StartsWith(".AspNetCore.Mvc.CookieTempDataProvider="));
        using var settings = await fixture.SendAsync($"/WorkSpace/Settings/{workspaceId}", data.Owner.Id, null, cookie.Split(';')[0]);
        Assert.Contains("The member could not be demoted.", await settings.Content.ReadAsStringAsync());
        await db.Entry(data.Member).ReloadAsync();
        await db.Entry(data.Workspace).ReloadAsync();
        Assert.Equal(workspaceId, data.Member.WorkspaceId);
        Assert.Equal(data.Owner.Id, data.Workspace.OwnerId);
        Assert.Equal(new[] { SystemRoles.Admin }, await manager.GetRolesAsync(data.Member));
    }

    private sealed class RejectSecondRoleValidation : IUserValidator<User>
    {
        public int UserId { get; set; }
        public int Calls { get; private set; }

        public Task<IdentityResult> ValidateAsync(UserManager<User> manager, User user) =>
            Task.FromResult(user.Id == UserId && UserId > 0 && ++Calls == 2
                ? IdentityResult.Failed(new IdentityError { Code = "WorkspaceTestRoleFailure" })
                : IdentityResult.Success);
    }

    private sealed class WorkspaceData(WorkFlowContext db) : IAsyncDisposable
    {
        public User Owner { get; } = NewUser("owner");
        public User Member { get; } = NewUser("member");
        public WorkSpace Workspace { get; } = new() { Name = $"Workspace test {Guid.NewGuid():N}" };
        public int? TaskId { get; set; }

        public async Task SeedAsync(UserManager<User> manager)
        {
            Assert.True((await manager.CreateAsync(Owner)).Succeeded);
            Assert.True((await manager.CreateAsync(Member)).Succeeded);
            Workspace.OwnerId = Owner.Id;
            db.WorkSpaces.Add(Workspace);
            await db.SaveChangesAsync();
            Owner.WorkspaceId = Workspace.Id;
            Member.WorkspaceId = Workspace.Id;
            Assert.True((await manager.AddToRoleAsync(Member, SystemRoles.Admin)).Succeeded);
        }

        private static User NewUser(string label)
        {
            var email = $"workspace-test-{label}-{Guid.NewGuid():N}@example.invalid";
            return new User { Email = email, UserName = email, FullName = $"Workspace test {label}" };
        }

        public async ValueTask DisposeAsync()
        {
            db.ChangeTracker.Clear();
            var accountIds = new[] { Owner.Id, Member.Id }.Where(id => id > 0).ToArray();
            if (accountIds.Length == 0) return;

            await using var transaction = await db.Database.BeginTransactionAsync();
            if (TaskId is int taskId)
                await db.Tasks.Where(task => task.Id == taskId && task.CreatedByUserId == Owner.Id).ExecuteDeleteAsync();
            await db.ActivityLogs.Where(log => log.UserId == Owner.Id && log.EntityId == Workspace.Id).ExecuteDeleteAsync();
            await db.Users.Where(user => accountIds.Contains(user.Id))
                .ExecuteUpdateAsync(update => update.SetProperty(user => user.WorkspaceId, (int?)null));
            await db.WorkSpaces.Where(workspace => workspace.Id == Workspace.Id && workspace.OwnerId == Owner.Id).ExecuteDeleteAsync();
            await db.Users.Where(user => accountIds.Contains(user.Id)).ExecuteDeleteAsync();
            await transaction.CommitAsync();
        }
    }
}

// Requires an existing SQL Server test database with the current schema and seeded Identity roles.
public sealed class WorkspaceSqlFactAttribute : FactAttribute
{
    internal static string? Connection => Environment.GetEnvironmentVariable("TASKFLOW_TEST_SQL_CONNECTION");

    public WorkspaceSqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Connection))
            Skip = "Set TASKFLOW_TEST_SQL_CONNECTION to run the SQL Server workspace tests.";
    }
}
