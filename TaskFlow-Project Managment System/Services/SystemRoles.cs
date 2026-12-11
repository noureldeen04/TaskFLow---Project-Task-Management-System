using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models;

namespace TaskFlow_Project_Managment_System.Services;

internal static class SystemRoles
{
    public const string Admin = "Admin";
    public const string User = "User";

    /// <summary>
    /// Held by every user who owns at least one workspace (WorkSpace.OwnerId). It gates creating and
    /// switching workspaces. Ownership of a specific workspace is still decided by OwnerId.
    /// </summary>
    public const string Owner = "Owner";

    // For [Authorize(Roles = ...)]: a comma-separated list means "any of these roles".
    public const string AdminOrOwner = Admin + "," + Owner;

    private static readonly string[] AllRoles = [Admin, User, Owner];

    // Grants Owner when the user owns a workspace; called after a workspace is created.
    public static async Task<IdentityResult> EnsureOwnerRoleAsync(UserManager<User> users, User user) =>
        await users.IsInRoleAsync(user, Owner) ? IdentityResult.Success : await users.AddToRoleAsync(user, Owner);

    // Revokes Owner once the user owns no workspace; called after a workspace is deleted.
    public static async Task<IdentityResult> RemoveOwnerRoleIfNoWorkspacesAsync(
        UserManager<User> users, WorkFlowContext db, User user)
    {
        if (await db.WorkSpaces.AnyAsync(workspace => workspace.OwnerId == user.Id) ||
            !await users.IsInRoleAsync(user, Owner)) return IdentityResult.Success;
        return await users.RemoveFromRoleAsync(user, Owner);
    }

    // Use the caller's transaction so the account role and workspace membership commit together.
    public static async Task<IdentityResult> SetRoleAsync(UserManager<User> users, User user, string role)
    {
        var previousRole = role == Admin ? User : Admin;
        if (!await users.IsInRoleAsync(user, role))
        {
            var added = await users.AddToRoleAsync(user, role);
            if (!added.Succeeded) return added;
        }

        return await users.IsInRoleAsync(user, previousRole)
            ? await users.RemoveFromRoleAsync(user, previousRole)
            : IdentityResult.Success;
    }

    public static async Task RefreshCookieRolesAsync(CookieValidatePrincipalContext context)
    {
        await SecurityStampValidator.ValidatePrincipalAsync(context);
        if (context.Principal is not { } principal) return;

        // Keep ordinary security-stamp validation and renew the ticket only if its roles changed.
        await using var scope = context.HttpContext.RequestServices.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        if (!int.TryParse(users.GetUserId(principal), out var userId)) return;
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        var roles = await (from membership in db.UserRoles
                           join role in db.Roles on membership.RoleId equals role.Id
                           where membership.UserId == userId && AllRoles.Contains(role.Name!)
                           select role.Name!).ToListAsync(context.HttpContext.RequestAborted);
        if (AllRoles.All(role => principal.IsInRole(role) == roles.Contains(role))) return;

        var signIn = scope.ServiceProvider.GetRequiredService<SignInManager<User>>();
        var user = await signIn.ValidateSecurityStampAsync(principal);
        if (user is null)
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
            return;
        }

        context.ReplacePrincipal(await signIn.CreateUserPrincipalAsync(user));
        context.ShouldRenew = true;
    }

    public static IQueryable<SystemRoleAssignment> ReadRoles(WorkFlowContext db) =>
        from membership in db.UserRoles
        join role in db.Roles on membership.RoleId equals role.Id
        where role.Name == Admin || role.Name == User
        select new SystemRoleAssignment { UserId = membership.UserId, Name = role.Name! };

    public sealed class SystemRoleAssignment
    {
        public int UserId { get; init; }
        public required string Name { get; init; }
    }

    public static async Task InitializeAsync(IServiceScopeFactory scopes)
    {
        foreach (var name in AllRoles)
        {
            // A failed concurrent insert must not stay tracked when creating the next role.
            await using var scope = scopes.CreateAsyncScope();
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<int>>>();
            if (await roles.RoleExistsAsync(name)) continue;

            IdentityResult result;
            try
            {
                result = await roles.CreateAsync(new IdentityRole<int>(name));
            }
            catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
            {
                if (await roles.RoleExistsAsync(name)) continue;
                throw;
            }

            if (result.Succeeded) continue;
            if (result.Errors.All(error => error.Code == nameof(IdentityErrorDescriber.DuplicateRoleName)) &&
                await roles.RoleExistsAsync(name)) continue;

            throw new InvalidOperationException(
                $"Could not initialize Identity role '{name}': {string.Join(", ", result.Errors.Select(error => error.Description))}");
        }

        await SyncOwnerRolesAsync(scopes);
    }

    // Brings the Owner role in line with workspace ownership, e.g. for owners who existed before the role.
    private static async Task SyncOwnerRolesAsync(IServiceScopeFactory scopes)
    {
        await using var scope = scopes.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();

        var ownerIds = await db.WorkSpaces.Select(workspace => workspace.OwnerId).Distinct().ToListAsync();
        var roleHolders = await users.GetUsersInRoleAsync(Owner);

        foreach (var user in await db.Users.Where(user => ownerIds.Contains(user.Id)).ToListAsync())
            if (roleHolders.All(holder => holder.Id != user.Id))
                ThrowIfFailed(await users.AddToRoleAsync(user, Owner), user.Id);

        foreach (var user in roleHolders.Where(holder => !ownerIds.Contains(holder.Id)))
            ThrowIfFailed(await users.RemoveFromRoleAsync(user, Owner), user.Id);

        static void ThrowIfFailed(IdentityResult result, int userId)
        {
            if (!result.Succeeded)
                throw new InvalidOperationException(
                    $"Could not update the Owner role for user {userId}: {string.Join(", ", result.Errors.Select(error => error.Code))}");
        }
    }
}
