using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Models.Enums;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow.Collaboration.Tests;

public sealed class IdentityRoleTests
{
    [Fact]
    public async Task RepeatedInitializationPreservesRolesAndWorkspaceUsers()
    {
        await using var fixture = await CollaborationFixture.CreateAsync(useIdentity: true);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        var original = await db.Roles.OrderBy(role => role.Name).Select(role => role.Id).ToListAsync();

        await SystemRoles.InitializeAsync(fixture.App.Services.GetRequiredService<IServiceScopeFactory>());

        var roles = await db.Roles.AsNoTracking().OrderBy(role => role.Name).ToListAsync();
        Assert.Equal(new[] { "Admin", "User" }, roles.Select(role => role.Name));
        Assert.Equal(original, roles.Select(role => role.Id));
        Assert.Empty(await db.UserRoles.ToListAsync());
        Assert.Equal(1, (await db.WorkSpaces.FindAsync(10))!.OwnerId);
        Assert.Equal(WorkspaceRole.Admin, (await db.Users.FindAsync(3))!.WorkspaceRole);
    }

    [Fact]
    public async Task PublicRegistrationAlwaysAssignsOnlyUser()
    {
        await using var fixture = await CollaborationFixture.CreateAsync(useIdentity: true);
        const string email = "registration@example.invalid";
        using var response = await fixture.PostAsync("/Account/Register", new()
        {
            ["Email"] = email, ["FullName"] = "New user", ["Password"] = "Fixture-Password9!",
            ["ConfirmPassword"] = "Fixture-Password9!", ["Role"] = "Admin"
        }, formPage: "/Account/Register");
        Assert.StartsWith("/Account/VerifyEmail", response.Headers.Location?.OriginalString);

        await using var scope = fixture.App.Services.CreateAsyncScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = await manager.FindByEmailAsync(email);
        Assert.NotNull(user);
        Assert.Equal(new[] { "User" }, await manager.GetRolesAsync(user));
        Assert.False(user.EmailConfirmed);
        Assert.Null(user.WorkspaceId);
    }
}
