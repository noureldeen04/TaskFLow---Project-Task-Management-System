using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace TaskFlow_Project_Managment_System.Services;

public sealed class ProjectSelectionService(
    IDataProtectionProvider protectionProvider,
    WorkspaceAccessService workspaceAccess,
    IHttpContextAccessor httpContextAccessor)
{
    private const string CookieName = "SelectedProject";
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);

    public async Task<int?> GetSelectedProjectIdAsync(int workspaceId, IReadOnlyCollection<int> authorizedProjectIds)
    {
        var httpContext = httpContextAccessor.HttpContext;
        var userId = await workspaceAccess.GetCurrentUserIdAsync();
        if (httpContext is null || userId is null ||
            !httpContext.Request.Cookies.TryGetValue(CookieName, out var cookie))
            return null;

        try
        {
            var value = Protector(userId.Value).Unprotect(cookie);
            var parts = value.Split(':');
            if (parts.Length == 2 &&
                int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var savedWorkspaceId) &&
                int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var projectId) &&
                savedWorkspaceId == workspaceId && authorizedProjectIds.Contains(projectId))
                return projectId;
        }
        catch (CryptographicException)
        {
        }

        Clear(httpContext);
        return null;
    }

    public async Task<bool> SelectAsync(int workspaceId, int projectId, IReadOnlyCollection<int> authorizedProjectIds)
    {
        var httpContext = httpContextAccessor.HttpContext;
        var userId = await workspaceAccess.GetCurrentUserIdAsync();
        if (httpContext is null || userId is null || !authorizedProjectIds.Contains(projectId))
            return false;

        var value = string.Create(CultureInfo.InvariantCulture, $"{workspaceId}:{projectId}");
        httpContext.Response.Cookies.Append(CookieName, Protector(userId.Value).Protect(value), new CookieOptions
        {
            HttpOnly = true,
            IsEssential = true,
            SameSite = SameSiteMode.Lax,
            Secure = httpContext.Request.IsHttps,
            Path = "/",
            MaxAge = Lifetime
        });
        return true;
    }

    private IDataProtector Protector(int userId) =>
        protectionProvider.CreateProtector("TaskFlow.ProjectSelection.v1", userId.ToString(CultureInfo.InvariantCulture));

    private static void Clear(HttpContext httpContext) =>
        httpContext.Response.Cookies.Delete(CookieName, new CookieOptions { Path = "/" });
}
