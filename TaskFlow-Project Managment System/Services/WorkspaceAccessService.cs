using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Context;
using TaskFlow_Project_Managment_System.Models;

namespace TaskFlow_Project_Managment_System.Services;

public sealed record WorkspaceAccess(int WorkspaceId, bool IsOwner, bool IsMember, bool IsAdmin)
{
    public bool IsOwnerOrAdmin => IsOwner || IsAdmin;
}

public sealed class WorkspaceAccessService(
    WorkFlowContext db,
    UserManager<User> userManager,
    IHttpContextAccessor httpContextAccessor)
{
    private const string SelectionCookie = "SelectedWorkspaceId";
    private Task<User?>? _currentUser;
    private Task<int?>? _selectedWorkspaceId;
    private Task<bool>? _isAdmin;

    public Task<User?> GetCurrentUserAsync() => _currentUser ??=
        httpContextAccessor.HttpContext?.User is { Identity.IsAuthenticated: true } principal
            ? userManager.GetUserAsync(principal)
            : Task.FromResult<User?>(null);

    public async Task<int?> GetCurrentUserIdAsync() => (await GetCurrentUserAsync())?.Id;

    private Task<bool> IsAdminAsync(User user) => _isAdmin ??= userManager.IsInRoleAsync(user, SystemRoles.Admin);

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
        if (httpContext is null || await GetAccessAsync(workspaceId) is null) return false;

        httpContext.Response.Cookies.Append(
            SelectionCookie,
            workspaceId.ToString(CultureInfo.InvariantCulture),
            new CookieOptions
            {
                Expires = DateTimeOffset.UtcNow.AddDays(30),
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
            TryParseWorkspaceId(httpContext.Request.Cookies[SelectionCookie], out var savedId) &&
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

        if (httpContext.Request.Cookies.TryGetValue(SelectionCookie, out var savedSelection) &&
            TryParseWorkspaceId(savedSelection, out var savedId) &&
            await GetAccessAsync(savedId) is not null)
            return savedId;

        var accessibleIds = (await QueryAccessibleWorkspacesAsync()).Select(workspace => workspace.Id);
        if (user.WorkspaceId is int membershipId && await accessibleIds.ContainsAsync(membershipId))
            return membershipId;

        var candidates = await accessibleIds.Take(2).ToListAsync();
        return candidates.Count == 1 ? candidates[0] : null;
    }

    private static bool TryParseWorkspaceId(string? value, out int id) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0;

    private static void ClearSelectionCookie(HttpContext httpContext) =>
        httpContext.Response.Cookies.Delete(SelectionCookie, new CookieOptions { Path = "/" });
}
