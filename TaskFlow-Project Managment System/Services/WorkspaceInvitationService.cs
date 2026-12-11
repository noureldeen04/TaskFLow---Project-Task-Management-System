using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Models.Enums;

namespace TaskFlow_Project_Managment_System.Services;

public enum InvitationManagementResult { Success, NotFound, Forbidden, AlreadyHasAccess, Retry, PlanLimitReached }

public enum InvitationAcceptanceResult { Accepted, AlreadyHasAccess, Unavailable, WrongAccount, DifferentWorkspace, Retry }

public sealed class WorkspaceInvitationService(
    WorkFlowContext db,
    WorkspaceAccessService workspaceAccess,
    UserManager<User> userManager,
    IDataProtectionProvider dataProtection,
    IAccountEmailSender emailSender,
    IConfiguration configuration,
    IWebHostEnvironment environment,
    NotificationService notificationService,
    ActivityLogService activityLog,
    SubscriptionService subscriptions,
    ILogger<WorkspaceInvitationService> logger)
{
    public const string ContinuationCookie = "TaskFlow.WorkspaceInvitation";
    public const string Pending = "Pending";
    private const string Accepted = "Accepted";
    private const string Canceled = "Canceled";
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);
    private readonly ITimeLimitedDataProtector _protector =
        dataProtection.CreateProtector("TaskFlow.WorkspaceInvitation.v2").ToTimeLimitedDataProtector();

    public static DateTimeOffset ExpiresAt(WorkspaceInvitation invitation) =>
        new(DateTime.SpecifyKind(invitation.CreatedAt.Add(Lifetime), DateTimeKind.Utc));

    public static string DisplayStatus(WorkspaceInvitation invitation) =>
        invitation.Status == Pending && ExpiresAt(invitation) <= DateTimeOffset.UtcNow ? "Expired" : invitation.Status;

    public Uri? GetPublicOrigin()
    {
        if (!Uri.TryCreate(configuration["Application:PublicBaseUrl"], UriKind.Absolute, out var origin) ||
            (origin.Scheme != Uri.UriSchemeHttps && (!environment.IsDevelopment() || origin.Scheme != Uri.UriSchemeHttp)) ||
            origin.AbsolutePath != "/" || origin.Query.Length != 0 || origin.Fragment.Length != 0 ||
            origin.UserInfo.Length != 0 || string.IsNullOrEmpty(origin.Host))
            return null;

        return origin;
    }

    public async Task<(InvitationManagementResult Result, WorkspaceInvitation? Invitation)> PrepareAsync(
        int workspaceId, string email, CancellationToken cancellationToken)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            var authorization = await AuthorizeManagementAsync(workspaceId);
            if (authorization != InvitationManagementResult.Success) return (authorization, null);

            var workspace = await db.WorkSpaces.SingleAsync(w => w.Id == workspaceId, cancellationToken);
            var inviter = (await workspaceAccess.GetCurrentUserAsync())!;
            var normalizedEmail = userManager.NormalizeEmail(email);
            var alreadyHasAccess = await db.Users.AnyAsync(user =>
                (user.Id == workspace.OwnerId || user.WorkspaceId == workspaceId) &&
                (user.NormalizedEmail == normalizedEmail ||
                 (user.Email != null && user.Email.ToUpper() == normalizedEmail)), cancellationToken);
            if (alreadyHasAccess) return (InvitationManagementResult.AlreadyHasAccess, null);

            var now = DateTime.UtcNow;
            var cutoff = now - Lifetime;
            // Read the pending range in the transaction so concurrent requests cannot insert duplicates.
            var pending = await db.Set<WorkspaceInvitation>()
                .Include(invitation => invitation.WorkSpace)
                .Include(invitation => invitation.InvitedByUser)
                .Where(invitation => invitation.WorkspaceId == workspaceId &&
                                     invitation.Status == Pending && invitation.CreatedAt > cutoff)
                .OrderByDescending(invitation => invitation.CreatedAt)
                .ToListAsync(cancellationToken);
            var invitation = pending.FirstOrDefault(item => userManager.NormalizeEmail(item.Email) == normalizedEmail);
            var isNewInvitation = false;
            if (invitation is null)
            {
                // Members plus pending invitations must fit the workspace's plan. Resending an existing invitation is fine.
                if (await subscriptions.CheckMemberLimitAsync(workspaceId, cancellationToken) is not null)
                    return (InvitationManagementResult.PlanLimitReached, null);

                invitation = new WorkspaceInvitation
                {
                    Email = email,
                    WorkspaceId = workspaceId,
                    WorkSpace = workspace,
                    InvitedByUserId = inviter.Id,
                    InvitedByUser = inviter,
                    Status = Pending,
                    CreatedAt = now
                };
                db.Set<WorkspaceInvitation>().Add(invitation);
                await activityLog.QueueAsync(workspaceId, ActivityEntityType.Workspace, workspaceId, ActivityActionType.Created,
                    $"Invitation was sent to '{invitation.Email}'.");
                await db.SaveChangesAsync(cancellationToken);
                isNewInvitation = true;
            }

            var invitedUserId = isNewInvitation
                ? await db.Users.AsNoTracking()
                    .Where(user => user.NormalizedEmail == normalizedEmail ||
                        (user.Email != null && user.Email.ToUpper() == normalizedEmail))
                    .Select(user => (int?)user.Id)
                    .FirstOrDefaultAsync(cancellationToken)
                : null;

            await transaction.CommitAsync(cancellationToken);

            if (isNewInvitation && invitedUserId is int targetUserId && targetUserId != inviter.Id)
            {
                var notification = notificationService.Create(
                    targetUserId,
                    workspaceId,
                    "Workspace invitation",
                    $"{inviter.FullName} invited you to join '{workspace.Name}'. Check your email to accept the invitation.",
                    "WorkspaceInvitation",
                    null);
                await db.SaveChangesAsync(cancellationToken);
                await notificationService.SendToUserAsync(notification);
            }

            return (InvitationManagementResult.Success, invitation);
        }
        catch (Exception exception) when (IsWriteConflict(exception))
        {
            return (InvitationManagementResult.Retry, null);
        }
    }

    public async Task<InvitationManagementResult> CancelAsync(int workspaceId, int invitationId, CancellationToken cancellationToken)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            var authorization = await AuthorizeManagementAsync(workspaceId);
            if (authorization != InvitationManagementResult.Success) return authorization;

            var cutoff = DateTime.UtcNow - Lifetime;
            var invitation = await db.Set<WorkspaceInvitation>().AsNoTracking()
                .Where(i => i.Id == invitationId && i.WorkspaceId == workspaceId &&
                            i.Status == Pending && i.CreatedAt > cutoff)
                .Select(i => new { i.Email })
                .SingleOrDefaultAsync(cancellationToken);
            if (invitation is null) return InvitationManagementResult.NotFound;

            var affected = await db.Set<WorkspaceInvitation>()
                .Where(i => i.Id == invitationId && i.WorkspaceId == workspaceId &&
                            i.Status == Pending && i.CreatedAt > cutoff)
                .ExecuteUpdateAsync(update => update.SetProperty(i => i.Status, Canceled), cancellationToken);
            if (affected == 0) return InvitationManagementResult.NotFound;

            await activityLog.QueueAsync(workspaceId, ActivityEntityType.Workspace, workspaceId, ActivityActionType.Removed,
                $"Invitation to '{invitation.Email}' was canceled.");
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return InvitationManagementResult.Success;
        }
        catch (Exception exception) when (IsWriteConflict(exception))
        {
            return InvitationManagementResult.Retry;
        }
    }

    public string CreateToken(WorkspaceInvitation invitation) =>
        _protector.Protect(JsonSerializer.Serialize(new InvitationLink(invitation.Id, invitation.WorkspaceId, invitation.Email)),
            ExpiresAt(invitation));

    public async Task<bool> SendAsync(WorkspaceInvitation invitation, Func<string, string?> createLink, CancellationToken cancellationToken)
    {
        var workspaceName = HtmlEncoder.Default.Encode(invitation.WorkSpace.Name);
        var inviterName = invitation.InvitedByUser?.FullName;
        var inviter = string.IsNullOrWhiteSpace(inviterName) ? "A workspace administrator" : HtmlEncoder.Default.Encode(inviterName);
        var expires = ExpiresAt(invitation).ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
        try
        {
            if (ExpiresAt(invitation) <= DateTimeOffset.UtcNow) return false;
            var link = createLink(CreateToken(invitation));
            if (link is null) return false;

            await emailSender.SendAsync(invitation.Email, "TaskFlow workspace invitation",
                $"<p>{inviter} invited you to join <strong>{workspaceName}</strong> on TaskFlow.</p>" +
                $"<p><a href=\"{HtmlEncoder.Default.Encode(link)}\">Accept invitation</a></p>" +
                $"<p>This invitation expires on {expires}.</p>", cancellationToken);
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning("Workspace invitation delivery was not confirmed. Failure type: {FailureType}.", exception.GetType().Name);
            return false;
        }
    }

    public Task<WorkspaceInvitation?> FindPendingAsync(string? token, CancellationToken cancellationToken) =>
        FindPendingAsync(token, trackChanges: false, cancellationToken);

    public bool MatchesInvitee(User? user, WorkspaceInvitation invitation) =>
        user is { EmailConfirmed: true } && !string.IsNullOrWhiteSpace(user.Email) &&
        userManager.NormalizeEmail(user.Email) == userManager.NormalizeEmail(invitation.Email);

    public async Task<(InvitationAcceptanceResult Result, int WorkspaceId)> AcceptAsync(
    string? token, CancellationToken cancellationToken)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            var invitation = await FindPendingAsync(token, trackChanges: true, cancellationToken);
            if (invitation is null) return (InvitationAcceptanceResult.Unavailable, 0);

            var user = await workspaceAccess.GetCurrentUserAsync();
            if (!MatchesInvitee(user, invitation)) return (InvitationAcceptanceResult.WrongAccount, 0);
            if (ExpiresAt(invitation) <= DateTimeOffset.UtcNow) return (InvitationAcceptanceResult.Unavailable, 0);

            var workspaceId = invitation.WorkspaceId;
            if (user!.WorkspaceId.HasValue && user.WorkspaceId != workspaceId)
                return (InvitationAcceptanceResult.DifferentWorkspace, 0);

            var alreadyHasAccess = invitation.WorkSpace.OwnerId == user.Id || user.WorkspaceId == workspaceId;
            if (!alreadyHasAccess)
            {
                var role = await SystemRoles.SetRoleAsync(userManager, user, SystemRoles.User);
                if (!role.Succeeded)
                {
                    logger.LogWarning("Workspace invitation role update failed for user {UserId}: {Codes}.",
                        user.Id, string.Join(", ", role.Errors.Select(error => error.Code)));
                    return (InvitationAcceptanceResult.Retry, 0);
                }
                user.WorkspaceId = workspaceId;
            }
            invitation.Status = Accepted;
            if (!alreadyHasAccess)
            {
                await activityLog.QueueAsync(workspaceId, ActivityEntityType.Workspace, workspaceId, ActivityActionType.Added,
                    $"Invitation accepted: {user.FullName} joined the workspace.");
            }
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            if (!alreadyHasAccess)
            {
                var notification = notificationService.Create(
                    invitation.InvitedByUserId,
                    workspaceId,
                    "Invitation accepted",
                    $"{user.FullName} accepted your invitation to '{invitation.WorkSpace.Name}'.",
                    "WorkspaceInvitationAccepted",
                    $"/WorkSpace/Details/{workspaceId}");
                await db.SaveChangesAsync(cancellationToken);
                await notificationService.SendToUserAsync(notification);
            }

            return (alreadyHasAccess ? InvitationAcceptanceResult.AlreadyHasAccess : InvitationAcceptanceResult.Accepted, workspaceId);
        }
        catch (Exception exception) when (exception is DbUpdateException or InvalidOperationException || IsWriteConflict(exception))
        {
            logger.LogWarning(exception, "Unable to commit workspace invitation acceptance.");
            return (InvitationAcceptanceResult.Retry, 0);
        }
    }

    private async Task<InvitationManagementResult> AuthorizeManagementAsync(int workspaceId)
    {
        var access = await workspaceAccess.GetAccessAsync(workspaceId);
        if (access is null) return InvitationManagementResult.NotFound;
        return access.IsOwnerOrAdmin ? InvitationManagementResult.Success : InvitationManagementResult.Forbidden;
    }

    private async Task<WorkspaceInvitation?> FindPendingAsync(string? token, bool trackChanges, CancellationToken cancellationToken)
    {
        if (token is null || token.Length is 0 or > 4096) return null;

        InvitationLink? link;
        try
        {
            link = JsonSerializer.Deserialize<InvitationLink>(_protector.Unprotect(token));
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException or JsonException)
        {
            return null;
        }
        if (link is null) return null;

        IQueryable<WorkspaceInvitation> invitations = db.Set<WorkspaceInvitation>().Include(invitation => invitation.WorkSpace);
        if (!trackChanges) invitations = invitations.Include(item => item.InvitedByUser).AsNoTracking();
        var cutoff = DateTime.UtcNow - Lifetime;
        var invitation = await invitations.SingleOrDefaultAsync(item =>
            item.Id == link.Id && item.WorkspaceId == link.WorkspaceId && item.Status == Pending &&
            item.CreatedAt > cutoff, cancellationToken);
        return invitation is not null && ExpiresAt(invitation) > DateTimeOffset.UtcNow &&
               string.Equals(invitation.Email, link.Email, StringComparison.Ordinal)
            ? invitation
            : null;
    }

    private static bool IsWriteConflict(Exception exception)
    {
        for (Exception? error = exception; error is not null; error = error.InnerException)
        {
            if (error is DbUpdateConcurrencyException or SqlException { Number: 1205 }) return true;
        }
        return false;
    }

    private sealed record InvitationLink(int Id, int WorkspaceId, string Email);
}
