using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models;

namespace TaskFlow_Project_Managment_System.Services;

public sealed record WorkspaceAccess(int WorkspaceId, bool IsOwner, bool IsMember, bool IsAdmin)
{
    public bool IsOwnerOrAdmin => IsOwner || IsAdmin;
    public bool CanDelete => IsOwner && !IsAdmin;
    public bool CanRename => IsOwner && !IsAdmin;
}

public sealed class WorkspaceAccessService(
    WorkFlowContext db,
    UserManager<User> userManager,
    IHttpContextAccessor httpContextAccessor,
    IDataProtectionProvider dataProtection)
{
    private const string SelectionCookie = "SelectedWorkspaceId";
    private static readonly TimeSpan SelectionLifetime = TimeSpan.FromDays(30);
    private Task<User?>? _currentUser;
    private Task<int?>? _selectedWorkspaceId;
    private Task<bool>? _isAdmin;

    public Task<User?> GetCurrentUserAsync() => _currentUser ??=
        httpContextAccessor.HttpContext?.User is { Identity.IsAuthenticated: true } principal
            ? userManager.GetUserAsync(principal)
            : Task.FromResult<User?>(null);

    public async Task<int?> GetCurrentUserIdAsync() => (await GetCurrentUserAsync())?.Id;

    private Task<bool> IsAdminAsync(User user) => _isAdmin ??= userManager.IsInRoleAsync(user, SystemRoles.Admin);

    public async Task<bool> IsCurrentUserAdminAsync() =>
        await GetCurrentUserAsync() is { } user && await IsAdminAsync(user);

    public async Task<string?> GetMembershipWorkspaceNameAsync() =>
        (await GetCurrentUserAsync())?.WorkspaceId is int workspaceId
            ? await db.WorkSpaces.Where(workspace => workspace.Id == workspaceId)
                .Select(workspace => workspace.Name).SingleOrDefaultAsync()
            : null;

    public async Task<int?> GetMyWorkspaceIdAsync()
    {
        var user = await GetCurrentUserAsync();
        if (user is null) return null;
        if (!await IsAdminAsync(user) && user.WorkspaceId is int membershipId &&
            await GetAccessAsync(membershipId) is not null) return membershipId;

        return await GetSelectedWorkspaceIdAsync();
    }

    public async Task<IQueryable<WorkSpace>> QueryAccessibleWorkspacesAsync()
    {
        var user = await GetCurrentUserAsync();
        if (user is null) return db.WorkSpaces.Where(workspace => false);
        if (await IsAdminAsync(user)) return db.WorkSpaces;
        return db.WorkSpaces.Where(workspace => workspace.OwnerId == user.Id || workspace.Id == user.WorkspaceId);
    }

    public async Task<IQueryable<WorkSpace>> QueryManageableWorkspacesAsync()
    {
        var user = await GetCurrentUserAsync();
        if (user is null) return db.WorkSpaces.Where(workspace => false);
        if (await IsAdminAsync(user)) return db.WorkSpaces;
        return db.WorkSpaces.Where(workspace => workspace.OwnerId == user.Id);
    }

    /// <summary>
    /// Full-access rule for workspace content: the Admin role anywhere, or the Owner role in a workspace the user
    /// owns. The Owner role alone only means "owns some workspace", so ownership of the selected one is checked too.
    /// </summary>
    public async Task<bool> CanManageSelectedWorkspaceAsync()
    {
        var principal = httpContextAccessor.HttpContext?.User;
        if (principal is null || !(principal.IsInRole(SystemRoles.Admin) || principal.IsInRole(SystemRoles.Owner)))
            return false;
        return await GetSelectedWorkspaceIdAsync() is int workspaceId &&
               await GetAccessAsync(workspaceId) is { IsOwnerOrAdmin: true };
    }

    /// <summary>True for actions marked [Authorize(Roles = SystemRoles.AdminOrOwner)].</summary>
    public static bool RequiresManager(Microsoft.AspNetCore.Mvc.Abstractions.ActionDescriptor action) =>
        action.EndpointMetadata.OfType<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>()
            .Any(attribute => attribute.Roles == SystemRoles.AdminOrOwner);

    public async Task<WorkspaceAccess?> GetAccessAsync(int workspaceId)
    {
        var user = await GetCurrentUserAsync();
        if (user is null || workspaceId <= 0) return null;

        var isAdmin = await IsAdminAsync(user);
        var workspace = await db.WorkSpaces.AsNoTracking()
            .Where(item => item.Id == workspaceId &&
                (isAdmin || item.OwnerId == user.Id || item.Id == user.WorkspaceId))
            .Select(item => new { item.Id, item.OwnerId })
            .SingleOrDefaultAsync();
        if (workspace is null) return null;

        var isOwner = workspace.OwnerId == user.Id;
        return new WorkspaceAccess(
            workspace.Id,
            isOwner,
            workspace.Id == user.WorkspaceId,
            isAdmin);
    }

    public Task<int?> GetSelectedWorkspaceIdAsync() =>
        _selectedWorkspaceId ??= ResolveSelectedWorkspaceIdAsync();

    public async Task<bool> TrySelectAsync(int workspaceId)
    {
        var httpContext = httpContextAccessor.HttpContext;
        var user = await GetCurrentUserAsync();
        if (httpContext is null || user is null || await GetAccessAsync(workspaceId) is null) return false;

        httpContext.Response.Cookies.Append(
            SelectionCookie,
            SelectionProtector(user.Id.ToString(CultureInfo.InvariantCulture))
                .Protect(workspaceId.ToString(CultureInfo.InvariantCulture), SelectionLifetime),
            new CookieOptions
            {
                Expires = DateTimeOffset.UtcNow.Add(SelectionLifetime),
                HttpOnly = true,
                IsEssential = true,
                SameSite = SameSiteMode.Lax,
                Secure = httpContext.Request.IsHttps,
                Path = "/"
            });
        _selectedWorkspaceId = Task.FromResult<int?>(workspaceId);
        return true;
    }

    public void ForgetSelectionIfMatches(int workspaceId)
    {
        var httpContext = httpContextAccessor.HttpContext;
        if (httpContext is not null &&
            userManager.GetUserId(httpContext.User) is string userId &&
            ReadSelectedId(httpContext, userId) is int savedId &&
            savedId == workspaceId)
        {
            ClearSelectionCookie(httpContext);
        }
        _selectedWorkspaceId = null;
    }

    private async Task<int?> ResolveSelectedWorkspaceIdAsync()
    {
        var httpContext = httpContextAccessor.HttpContext;
        var user = await GetCurrentUserAsync();
        if (httpContext is null || user is null) return null;

        if (ReadSelectedId(httpContext, user.Id.ToString(CultureInfo.InvariantCulture)) is int savedId &&
            await GetAccessAsync(savedId) is not null)
            return savedId;

        var accessibleIds = (await QueryAccessibleWorkspacesAsync()).Select(workspace => workspace.Id);
        if (user.WorkspaceId is int membershipId && await accessibleIds.ContainsAsync(membershipId))
            return membershipId;

        var candidates = await accessibleIds.Take(2).ToListAsync();
        return candidates.Count == 1 ? candidates[0] : null;
    }

    private int? ReadSelectedId(HttpContext httpContext, string userId)
    {
        if (!httpContext.Request.Cookies.TryGetValue(SelectionCookie, out var cookie)) return null;
        try
        {
            var value = SelectionProtector(userId).Unprotect(cookie);
            return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException)
        {
            return null;
        }
    }

    private ITimeLimitedDataProtector SelectionProtector(string userId) =>
        dataProtection.CreateProtector("TaskFlow.WorkspaceSelection.v1", userId).ToTimeLimitedDataProtector();

    private static void ClearSelectionCookie(HttpContext httpContext) =>
        httpContext.Response.Cookies.Delete(SelectionCookie, new CookieOptions { Path = "/" });
}
