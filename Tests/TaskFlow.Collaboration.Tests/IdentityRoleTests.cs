using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models;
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
        Assert.Equal(new[] { "Admin", "Owner", "User" }, roles.Select(role => role.Name));
        Assert.Equal(original, roles.Select(role => role.Id));
        // Only the two workspace owners (users 1 and 4) hold a role, Owner, and it is not duplicated.
        var ownerRoleId = roles.Single(role => role.Name == SystemRoles.Owner).Id;
        var links = await db.UserRoles.AsNoTracking().OrderBy(link => link.UserId).ToListAsync();
        Assert.Equal(new[] { 1, 4 }, links.Select(link => link.UserId));
        Assert.All(links, link => Assert.Equal(ownerRoleId, link.RoleId));
        Assert.Equal(1, (await db.WorkSpaces.FindAsync(10))!.OwnerId);
        Assert.Equal(10, (await db.Users.FindAsync(3))!.WorkspaceId);
    }

    [Fact]
    public async Task PublicRegistrationAssignsOwnerAndPreservesItOnStartup()
    {
        await using var fixture = await CollaborationFixture.CreateAsync(useIdentity: true);
        const string email = "registration@example.invalid";
        using var response = await fixture.PostAsync("/Account/Register", new()
        {
            ["Email"] = email, ["FullName"] = "New user", ["Password"] = "Fixture-Password9!",
            ["ConfirmPassword"] = "Fixture-Password9!", ["Role"] = "Admin"
        }, formPage: "/Account/Register");
        Assert.StartsWith("/Account/VerifyEmail", response.Headers.Location?.OriginalString);

        await SystemRoles.InitializeAsync(fixture.App.Services.GetRequiredService<IServiceScopeFactory>());

        await using var scope = fixture.App.Services.CreateAsyncScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = await manager.FindByEmailAsync(email);
        Assert.NotNull(user);
        Assert.Equal(new[] { SystemRoles.Owner }, await manager.GetRolesAsync(user));
        Assert.False(user.EmailConfirmed);
        Assert.Null(user.WorkspaceId);
    }
}
