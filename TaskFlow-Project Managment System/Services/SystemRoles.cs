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
        var roles = await ReadRoles(db).Where(role => role.UserId == userId)
            .Select(role => role.Name).ToListAsync(context.HttpContext.RequestAborted);
        if (principal.IsInRole(Admin) == roles.Contains(Admin) &&
            principal.IsInRole(User) == roles.Contains(User)) return;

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
        foreach (var name in new[] { Admin, User })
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
    }
}
