using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace TaskFlow_Project_Managment_System.Services;

internal static class SystemRoles
{
    public const string Admin = "Admin";
    public const string User = "User";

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
