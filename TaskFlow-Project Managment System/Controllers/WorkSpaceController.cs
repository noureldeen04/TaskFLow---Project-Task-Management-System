using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using System.Data;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Models.Enums;
using TaskFlow_Project_Managment_System.Models.ViewModels;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow_Project_Managment_System.Controllers
{
    [Authorize]
    public class WorkSpaceController : Controller
    {
        private readonly WorkFlowContext _context;
        private readonly WorkspaceAccessService _workspaceAccess;
        private readonly UserManager<User> _userManager;
        private readonly WorkspaceInvitationService _invitations;
        private readonly IWebHostEnvironment _environment;
        private readonly AttachmentStorage _attachmentStorage;
        private readonly ILogger<WorkSpaceController> _logger;
        private readonly SystemSettingsService _systemSettings;
        private readonly SubscriptionService _subscriptions;
        private const string UnavailableInvitation = "This invitation is invalid, has expired, or is no longer available. Ask a workspace administrator for a new link.";

        public WorkSpaceController(WorkFlowContext context, WorkspaceAccessService workspaceAccess,
            WorkspaceInvitationService invitations, UserManager<User> userManager, IWebHostEnvironment environment, AttachmentStorage attachmentStorage,
            SystemSettingsService systemSettings, SubscriptionService subscriptions, ILogger<WorkSpaceController> logger)
        {
            _systemSettings = systemSettings;
            _subscriptions = subscriptions;
            _context = context;
            _workspaceAccess = workspaceAccess;
            _userManager = userManager;
            _invitations = invitations;
            _environment = environment;
            _attachmentStorage = attachmentStorage;
            _logger = logger;
        }

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            var userId = await _workspaceAccess.GetCurrentUserIdAsync();
            if (userId is null) return Challenge();

            var workspaces = await (await _workspaceAccess.QueryAccessibleWorkspacesAsync())
                .AsNoTracking()
                .Include(workspace => workspace.Teams)
                .Include(workspace => workspace.Projects)
                .OrderByDescending(workspace => workspace.CreatedAt)
                .ToListAsync();

            ViewData["CanCreateWorkspace"] = User.IsInRole(SystemRoles.Owner);
            if (!await _workspaceAccess.IsCurrentUserAdminAsync())
                ViewData["WorkspaceDeletionOwnerId"] = userId;
            return View(workspaces);
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> MyWorkspace()
        {
            if (await _workspaceAccess.GetCurrentUserIdAsync() is null) return Challenge();
            if (await _workspaceAccess.GetMyWorkspaceIdAsync() is int id && await _workspaceAccess.TrySelectAsync(id))
                return RedirectToAction(nameof(Details), new { id });

            return RedirectToAction(nameof(ChooseWorkspace));
        }

        [HttpGet]
        public async Task<IActionResult> ChooseWorkspace()
        {
            if (await _workspaceAccess.GetCurrentUserIdAsync() is null) return Challenge();
            ViewData["CanSwitchWorkspace"] = User.IsInRole(SystemRoles.Owner);
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = SystemRoles.Owner)]
        public async Task<IActionResult> Select(int id, [FromForm] bool returnToDashboard = false)
        {
            if (await _workspaceAccess.GetCurrentUserIdAsync() is null) return Challenge();
            if (!ModelState.IsValid || id <= 0) return BadRequest();
            if (!await _workspaceAccess.TrySelectAsync(id)) return NotFound();
            return returnToDashboard
                ? RedirectToAction(nameof(DashboardController.Index), "Dashboard")
                : RedirectToAction(nameof(Details), new { id });
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var viewer = await _workspaceAccess.GetCurrentUserAsync();
            if (viewer is null) return Challenge();
            var access = await _workspaceAccess.GetAccessAsync(id);
            if (access is null) return NotFound();

            var workspace = await _context.WorkSpaces
                .AsNoTracking()
                .Include(workspace => workspace.Members)
                .Include(workspace => workspace.Projects.Where(project => !project.IsArchived || access.IsOwnerOrAdmin))
                .Include(workspace => workspace.Teams)
                    .ThenInclude(team => team.TeamMembers)
                        .ThenInclude(teamMember => teamMember.User)
                .Include(workspace => workspace.ActivityLogs)
                    .ThenInclude(activity => activity.User)
                .FirstOrDefaultAsync(workspace => workspace.Id == id);

            if (workspace == null)
            {
                return NotFound();
            }

            ViewData["CanManageWorkspace"] = access.IsOwnerOrAdmin;
            ViewData["CanDeleteWorkspace"] = access.CanDelete;
            ViewData["CanLeaveWorkspace"] = access.IsMember && !access.IsOwner;
            ViewData["ViewerRole"] = access.IsAdmin ? SystemRoles.Admin
                : await _userManager.IsInRoleAsync(viewer, SystemRoles.User) ? SystemRoles.User : null;
            if (access.IsOwnerOrAdmin)
            {
                workspace.Invitations = await _context.Set<WorkspaceInvitation>()
                    .AsNoTracking()
                    .Where(invitation => invitation.WorkspaceId == id)
                    .OrderByDescending(invitation => invitation.CreatedAt)
                    .ToListAsync();
            }

            return View(workspace);
        }

        [HttpGet]
        public async Task<IActionResult> Settings(int id, CancellationToken cancellationToken)
        {
            var actorId = await _workspaceAccess.GetCurrentUserIdAsync();
            if (actorId is null) return Challenge();

            var access = await _workspaceAccess.GetAccessAsync(id);
            if (access is null) return NotFound();
            if (!access.IsOwnerOrAdmin) return Forbid();

            var workspace = await _context.WorkSpaces.AsNoTracking()
                .Where(item => item.Id == id)
                .Select(item => new { item.Name, item.OwnerId })
                .SingleOrDefaultAsync(cancellationToken);
            if (workspace is null) return NotFound();

            var members = await _context.Users.AsNoTracking()
                .Where(user => user.WorkspaceId == id || user.Id == workspace.OwnerId)
                .OrderByDescending(user => user.Id == workspace.OwnerId)
                .ThenBy(user => user.FullName)
                .ThenBy(user => user.Id)
                .Select(user => new { user.Id, user.FullName, user.Email, user.WorkspaceId })
                .ToListAsync(cancellationToken);
            var memberIds = members.Select(user => user.Id).ToArray();
            var roles = (await SystemRoles.ReadRoles(_context).Where(role => memberIds.Contains(role.UserId))
                .ToListAsync(cancellationToken)).ToLookup(role => role.UserId, role => role.Name);

            return View(new WorkspaceSettingsViewModel(id, workspace.Name, members.Select(user =>
            {
                var isOwner = user.Id == workspace.OwnerId;
                var isMember = user.WorkspaceId == id;
                var isAdmin = roles[user.Id].Contains(SystemRoles.Admin);
                var role = isAdmin ? SystemRoles.Admin : roles[user.Id].SingleOrDefault();
                var canChangeRole = isMember && !isOwner && access.IsOwner;
                return new WorkspaceMemberViewModel(user.Id, user.FullName, user.Email, role, isOwner,
                    isMember && !isOwner && user.Id != actorId.Value,
                    canChangeRole && !isAdmin) { CanDemote = canChangeRole && isAdmin };
            }).ToList()));
        }

        [HttpPost, ValidateAntiForgeryToken]
        public Task<IActionResult> PromoteMember(int workspaceId, int userId, CancellationToken cancellationToken) =>
            ChangeMemberRoleAsync(workspaceId, userId, SystemRoles.Admin, cancellationToken);

        [HttpPost, ValidateAntiForgeryToken]
        public Task<IActionResult> DemoteMember(int workspaceId, int userId, CancellationToken cancellationToken) =>
            ChangeMemberRoleAsync(workspaceId, userId, SystemRoles.User, cancellationToken);

        private async Task<IActionResult> ChangeMemberRoleAsync(
            int workspaceId, int userId, string roleName, CancellationToken cancellationToken)
        {
            if (!ModelState.IsValid || workspaceId <= 0 || userId <= 0) return BadRequest();
            var promoting = roleName == SystemRoles.Admin;
            try
            {
                await using var transaction = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
                var actorId = await _workspaceAccess.GetCurrentUserIdAsync();
                if (actorId is null) return Challenge();
                var access = await _workspaceAccess.GetAccessAsync(workspaceId);
                if (access is null) return NotFound();
                if (!access.IsOwner || userId == actorId) return Forbid();

                var member = await _context.Users.SingleOrDefaultAsync(
                    user => user.Id == userId && user.WorkspaceId == workspaceId, cancellationToken);
                if (member is null) return NotFound();

                if (!promoting && !await _userManager.IsInRoleAsync(member, SystemRoles.Admin))
                    return Conflict();

                var role = await SystemRoles.SetRoleAsync(_userManager, member, roleName);
                if (role.Succeeded)
                {
                    await transaction.CommitAsync(cancellationToken);
                    TempData["WorkspaceMemberSuccess"] = promoting
                        ? $"{member.FullName} has platform-wide Admin access."
                        : $"{member.FullName} is now a User. Global Admin access was revoked.";
                    return RedirectToAction(nameof(Settings), new { id = workspaceId });
                }
                _logger.LogWarning("Workspace role update to {Role} for user {UserId} failed: {Codes}.", roleName, userId,
                    string.Join(", ", role.Errors.Select(error => error.Code)));
            }
            catch (Exception exception) when (exception is DbUpdateException or DbException or InvalidOperationException)
            {
                _logger.LogError(exception, "Unable to assign {Role} to user {UserId} in workspace {WorkspaceId}.", roleName, userId, workspaceId);
            }

            TempData["WorkspaceMemberError"] = promoting
                ? "The member could not be promoted. Please try again."
                : "The member could not be demoted. Please try again.";
            return RedirectToAction(nameof(Settings), new { id = workspaceId });
        }

        [HttpPost, ValidateAntiForgeryToken]
        public Task<IActionResult> RemoveMember(int workspaceId, int userId, CancellationToken cancellationToken) =>
            EndMembershipAsync(workspaceId, userId, cancellationToken);

        [HttpPost, ValidateAntiForgeryToken]
        public Task<IActionResult> LeaveWorkspace(int workspaceId, CancellationToken cancellationToken) =>
            EndMembershipAsync(workspaceId, null, cancellationToken);

        private async Task<IActionResult> EndMembershipAsync(int workspaceId, int? targetUserId, CancellationToken cancellationToken)
        {
            if (!ModelState.IsValid || workspaceId <= 0 || targetUserId is <= 0) return BadRequest();
            var isLeaving = targetUserId is null;
            try
            {
                await using var transaction = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
                var actorId = await _workspaceAccess.GetCurrentUserIdAsync();
                if (actorId is null) return Challenge();

                var access = await _workspaceAccess.GetAccessAsync(workspaceId);
                if (access is null) return NotFound();
                if (isLeaving)
                {
                    if (access.IsOwner || !access.IsMember) return Forbid();
                }
                else if (!access.IsOwnerOrAdmin || targetUserId == actorId) return Forbid();

                var userId = targetUserId ?? actorId.Value;
                var ownerId = await _context.WorkSpaces.AsNoTracking()
                    .Where(workspace => workspace.Id == workspaceId)
                    .Select(workspace => workspace.OwnerId)
                    .SingleAsync(cancellationToken);
                if (userId == ownerId) return Forbid();

                var member = await _context.Users.SingleOrDefaultAsync(
                    user => user.Id == userId && user.WorkspaceId == workspaceId, cancellationToken);
                if (member is null) return NotFound();
                var role = await SystemRoles.SetRoleAsync(_userManager, member, SystemRoles.User);
                if (!role.Succeeded)
                {
                    _logger.LogWarning("Workspace departure role update failed for user {UserId}: {Codes}.", userId,
                        string.Join(", ", role.Errors.Select(error => error.Code)));
                    return MembershipFailure(workspaceId, isLeaving);
                }

                var teams = await _context.TeamMembers
                    .Where(link => link.UserId == userId && link.Team.WorkspaceId == workspaceId)
                    .ToListAsync(cancellationToken);
                var assignments = await _context.TaskAssignees
                    .Where(link => link.UserId == userId && link.Task.projects.WorkspaceId == workspaceId)
                    .ToListAsync(cancellationToken);

                _context.TeamMembers.RemoveRange(teams);
                _context.TaskAssignees.RemoveRange(assignments);
                member.WorkspaceId = null;
                _context.ActivityLogs.Add(CreateWorkspaceActivity(workspaceId, workspaceId, actorId.Value,
                    ActivityActionType.Removed, isLeaving
                        ? $"{member.FullName} left the workspace."
                        : $"{member.FullName} was removed from the workspace."));

                await _context.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                TempData["WorkspaceMemberSuccess"] = isLeaving
                    ? "You left the workspace."
                    : $"{member.FullName} was removed from the workspace.";
            }
            catch (Exception exception) when (exception is DbUpdateException or DbException or InvalidOperationException)
            {
                _logger.LogError(exception, "Unable to end workspace membership for workspace {WorkspaceId}.", workspaceId);
                return MembershipFailure(workspaceId, isLeaving);
            }

            if (isLeaving)
            {
                _workspaceAccess.ForgetSelectionIfMatches(workspaceId);
                return RedirectToAction(nameof(Index));
            }
            return RedirectToAction(nameof(Settings), new { id = workspaceId });
        }

        private IActionResult MembershipFailure(int workspaceId, bool isLeaving)
        {
            TempData["WorkspaceMemberError"] = isLeaving
                ? "You could not leave the workspace. Please try again."
                : "The member could not be removed. Please try again.";
            return RedirectToAction(isLeaving ? nameof(Details) : nameof(Settings), new { id = workspaceId });
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> InviteMember(InviteMemberViewModel model, CancellationToken cancellationToken)
        {
            if (model.WorkspaceId <= 0) return BadRequest();
            if (!ModelState.IsValid)
            {
                var access = await _workspaceAccess.GetAccessAsync(model.WorkspaceId);
                if (access is null) return NotFound();
                if (!access.IsOwnerOrAdmin) return Forbid();

                TempData["InvitationError"] = "Enter a valid email address.";
                return RedirectToAction(nameof(Details), new { id = model.WorkspaceId });
            }

            var (result, invitation) = await _invitations.PrepareAsync(model.WorkspaceId, model.Email.Trim(), cancellationToken);
            if (result == InvitationManagementResult.NotFound) return NotFound();
            if (result == InvitationManagementResult.Forbidden) return Forbid();
            if (result == InvitationManagementResult.AlreadyHasAccess)
            {
                TempData["InvitationError"] = "This email already has access to this workspace.";
            }
            else if (result == InvitationManagementResult.PlanLimitReached)
            {
                TempData["InvitationError"] = "This workspace's plan has no room for another member (pending invitations count too). Cancel an invitation or ask a TaskFlow administrator to upgrade the plan.";
            }
            else if (invitation is null)
            {
                TempData["InvitationError"] = "The invitation could not be prepared. Please try again.";
            }
            else
            {
                var origin = _invitations.GetPublicOrigin();
                if (origin is null)
                {
                    _logger.LogWarning("Workspace invitation email was skipped because Application:PublicBaseUrl is missing or invalid.");
                    TempData["InvitationError"] = "The invitation is pending. Ask the TaskFlow administrator to configure the invitation link address, then submit the same email to retry.";
                }
                else if (await _invitations.SendAsync(invitation,
                    token => Url.ActionLink(nameof(OpenInvitation), "WorkSpace", new { token }, origin.Scheme, origin.Authority),
                    cancellationToken))
                {
                    TempData["InvitationSuccess"] = "Invitation email submitted for delivery.";
                }
                else
                {
                    TempData["InvitationError"] = "The invitation is pending, but email delivery could not be confirmed. Check the invitation email settings and submit the same address to retry.";
                }
            }

            return RedirectToAction(nameof(Details), new { id = model.WorkspaceId });
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteInvitation(int workspaceId, int id, CancellationToken cancellationToken)
        {
            if (!ModelState.IsValid || workspaceId <= 0 || id <= 0) return BadRequest();

            var result = await _invitations.CancelAsync(workspaceId, id, cancellationToken);
            if (result == InvitationManagementResult.NotFound) return NotFound();
            if (result == InvitationManagementResult.Forbidden) return Forbid();
            if (result == InvitationManagementResult.Success)
                TempData["InvitationSuccess"] = "Invitation canceled.";
            else
                TempData["InvitationError"] = "The invitation could not be canceled. Please try again.";

            return RedirectToAction(nameof(Details), new { id = workspaceId });
        }

        [AllowAnonymous, HttpGet, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<IActionResult> OpenInvitation([FromQuery] string? token, CancellationToken cancellationToken)
        {
            Response.Headers["Referrer-Policy"] = "no-referrer";
            var invitation = await _invitations.FindPendingAsync(token, cancellationToken);
            if (invitation is null)
            {
                ClearInvitation();
                return View(nameof(Invitation), new WorkspaceInvitationPageViewModel(Error: UnavailableInvitation));
            }

            var options = InvitationCookieOptions();
            options.Expires = WorkspaceInvitationService.ExpiresAt(invitation);
            Response.Cookies.Append(WorkspaceInvitationService.ContinuationCookie, token!, options);
            return RedirectToAction(nameof(Invitation));
        }

        [AllowAnonymous, HttpGet, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<IActionResult> Invitation(CancellationToken cancellationToken)
        {
            Response.Headers["Referrer-Policy"] = "no-referrer";
            var token = Request.Cookies[WorkspaceInvitationService.ContinuationCookie];
            var invitation = await _invitations.FindPendingAsync(token, cancellationToken);
            if (invitation is null)
            {
                if (token is not null) ClearInvitation();
                return View(new WorkspaceInvitationPageViewModel(Error: UnavailableInvitation));
            }

            if (User.Identity?.IsAuthenticated != true)
                return RedirectToAction(nameof(AccountController.InvitationAccess), "Account");

            if (!_invitations.MatchesInvitee(await _workspaceAccess.GetCurrentUserAsync(), invitation))
                return View(new WorkspaceInvitationPageViewModel(RequiresInvitedAccount: true, Proof: InvitationProof(token!)));

            return View(new WorkspaceInvitationPageViewModel(
                WorkspaceName: invitation.WorkSpace.Name,
                InvitedEmail: invitation.Email,
                InviterName: invitation.InvitedByUser?.FullName,
                ExpiresAt: WorkspaceInvitationService.ExpiresAt(invitation),
                Proof: InvitationProof(token!),
                Error: TempData["InvitationAcceptanceError"] as string));
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> SwitchAccount([FromForm] string? proof,
            [FromServices] SignInManager<User> signInManager, CancellationToken cancellationToken)
        {
            var token = Request.Cookies[WorkspaceInvitationService.ContinuationCookie];
            if (token is null || proof != InvitationProof(token))
                return RedirectToAction(nameof(Invitation));

            var invitation = await _invitations.FindPendingAsync(token, cancellationToken);
            if (invitation is null || _invitations.MatchesInvitee(await _workspaceAccess.GetCurrentUserAsync(), invitation))
                return RedirectToAction(nameof(Invitation));

            await signInManager.SignOutAsync();
            return RedirectToAction(nameof(AccountController.InvitationAccess), "Account");
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> AcceptInvitation([FromForm] string? proof, CancellationToken cancellationToken)
        {
            if (Request.Query.ContainsKey("role") ||
                (Request.HasFormContentType && (await Request.ReadFormAsync(cancellationToken)).ContainsKey("role")))
                return BadRequest();
            var token = Request.Cookies[WorkspaceInvitationService.ContinuationCookie];
            if (token is null || !string.Equals(proof, InvitationProof(token), StringComparison.Ordinal))
            {
                TempData["InvitationAcceptanceError"] = "The invitation has changed. Review it before accepting.";
                return RedirectToAction(nameof(Invitation));
            }

            var (result, workspaceId) = await _invitations.AcceptAsync(token, cancellationToken);
            switch (result)
            {
                case InvitationAcceptanceResult.Accepted:
                case InvitationAcceptanceResult.AlreadyHasAccess:
                    ClearInvitation();
                    await _workspaceAccess.TrySelectAsync(workspaceId);
                    TempData["InvitationSuccess"] = result == InvitationAcceptanceResult.Accepted
                        ? "You joined this workspace."
                        : "You already have access to this workspace.";
                    return RedirectToAction(nameof(Details), new { id = workspaceId });
                case InvitationAcceptanceResult.Unavailable:
                    ClearInvitation();
                    break;
                case InvitationAcceptanceResult.DifferentWorkspace:
                    TempData["InvitationAcceptanceError"] = "You already belong to a different workspace. Leave it or have your membership transferred before accepting this invitation.";
                    break;
                case InvitationAcceptanceResult.Retry:
                    TempData["InvitationAcceptanceError"] = "The invitation could not be accepted at this time. Please try again.";
                    break;
            }

            return RedirectToAction(nameof(Invitation));
        }

        // Bind the form to the displayed invitation without putting its bearer token in the form.
        private static string InvitationProof(string token) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

        private CookieOptions InvitationCookieOptions() => new()
        {
            HttpOnly = true,
            IsEssential = true,
            SameSite = SameSiteMode.Lax,
            Secure = !_environment.IsDevelopment() || Request.IsHttps,
            Path = Url.Content("~/")
        };

        private void ClearInvitation() =>
            Response.Cookies.Delete(WorkspaceInvitationService.ContinuationCookie, InvitationCookieOptions());

        [AllowAnonymous, HttpPost, ValidateAntiForgeryToken]
        public IActionResult LeaveInvitation()
        {
            ClearInvitation();
            return RedirectToAction(nameof(AccountController.Login), "Account");
        }

        [HttpGet]
        [Authorize(Roles = SystemRoles.Owner)]
        public async Task<IActionResult> Create()
        {
            if (await _workspaceAccess.GetCurrentUserIdAsync() is null) return Challenge();
            ViewData["HasAccessibleWorkspaces"] = true;
            return View(new CreateWorkspaceViewModel());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = SystemRoles.Owner)]
        public async Task<IActionResult> Create(CreateWorkspaceViewModel model)
        {
            WorkSpace workspace;
            try
            {
                await using var transaction = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable);
                var user = await _workspaceAccess.GetCurrentUserAsync();
                if (user is null) return Challenge();
                if (!ModelState.IsValid)
                {
                    TempData["WorkspaceError"] = "Please enter a valid Workspace name and description.";
                    return RedirectToAction(nameof(Index));
                }

                workspace = new WorkSpace
                {
                    Name = model.Name.Trim(),
                    Description = string.IsNullOrWhiteSpace(model.Description) ? null : model.Description.Trim(),
                    OwnerId = user.Id
                };
                _context.WorkSpaces.Add(workspace);
                await _context.SaveChangesAsync();
                var ownerRole = await SystemRoles.EnsureOwnerRoleAsync(_userManager, user);
                if (!ownerRole.Succeeded)
                {
                    // Returning without CommitAsync rolls the transaction back, so the workspace is not kept.
                    _logger.LogError("Could not grant Owner to user {UserId}: {Codes}.", user.Id,
                        string.Join(", ", ownerRole.Errors.Select(error => error.Code)));
                    TempData["WorkspaceError"] = "The workspace could not be created. Please try again.";
                    return RedirectToAction(nameof(Index));
                }
                user.WorkspaceId ??= workspace.Id;
                // New workspaces start on the default plan chosen in the Admin Panel.
                _subscriptions.AddForNewWorkspace(workspace.Id, (await _systemSettings.GetAsync()).DefaultPlan);
                _context.ActivityLogs.Add(CreateWorkspaceActivity(workspace.Id, workspace.Id, user.Id,
                    ActivityActionType.Created, $"Workspace '{workspace.Name}' was created."));

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();
            }
            catch (Exception exception) when (exception is DbUpdateException or DbException)
            {
                _logger.LogError(exception, "Unable to save the new workspace.");
                TempData["WorkspaceError"] = "Workspace creation could not be confirmed. Check your workspaces before trying again.";
                return RedirectToAction(nameof(Index));
            }

            TempData["WorkspaceSuccess"] = $"Workspace '{workspace.Name}' was created.";
            try
            {
                if (await _workspaceAccess.TrySelectAsync(workspace.Id))
                    return RedirectToAction(nameof(Details), new { id = workspace.Id });
            }
            catch (Exception exception) when (exception is DbException or InvalidOperationException or IOException)
            {
                _logger.LogWarning(exception, "Workspace {WorkspaceId} was created but could not be selected.", workspace.Id);
            }

            TempData["WorkspaceSelectionWarning"] = "Select the new workspace from your workspace list.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Rename(RenameWorkspaceViewModel model, CancellationToken cancellationToken)
        {
            if (model.Id <= 0) return BadRequest();
            try
            {
                await using var transaction = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
                var actorId = await _workspaceAccess.GetCurrentUserIdAsync();
                if (actorId is null) return Challenge();

                var access = await _workspaceAccess.GetAccessAsync(model.Id);
                if (access is null) return NotFound();
                if (!access.CanRename) return Forbid();
                if (!ModelState.IsValid)
                {
                    TempData["WorkspaceError"] = "Enter a workspace name of 1 to 100 characters.";
                    return RedirectToAction(nameof(Details), new { id = model.Id });
                }

                var workspace = await _context.WorkSpaces.SingleAsync(item => item.Id == model.Id, cancellationToken);
                workspace.Name = model.Name.Trim();
                _context.ActivityLogs.Add(CreateWorkspaceActivity(workspace.Id, workspace.Id, actorId.Value,
                    ActivityActionType.Updated, $"Workspace renamed to '{workspace.Name}'."));
                await _context.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                TempData["WorkspaceSuccess"] = "Workspace renamed.";
            }
            catch (Exception exception) when (exception is DbUpdateException or DbException)
            {
                _logger.LogError(exception, "Unable to rename workspace {WorkspaceId}.", model.Id);
                TempData["WorkspaceError"] = "The workspace could not be renamed. Please try again.";
            }
            return RedirectToAction(nameof(Details), new { id = model.Id });
        }

        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var user = await _workspaceAccess.GetCurrentUserAsync();
            if (user is null) return Challenge();

            var workspace = await (await _workspaceAccess.QueryManageableWorkspacesAsync())
                .FirstOrDefaultAsync(workspace => workspace.Id == id);

            if (workspace == null)
            {
                return NotFound();
            }

            var model = new EditWorkspaceViewModel
            {
                Id = workspace.Id,
                Name = workspace.Name,
                Description = workspace.Description
            };

            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(EditWorkspaceViewModel model)
        {
            var user = await _workspaceAccess.GetCurrentUserAsync();
            if (user is null) return Challenge();

            var workspace = await (await _workspaceAccess.QueryManageableWorkspacesAsync())
                .FirstOrDefaultAsync(workspace => workspace.Id == model.Id);

            if (workspace == null)
            {
                return NotFound();
            }
            if (!ModelState.IsValid) return View(model);

            workspace.Name = model.Name.Trim();
            workspace.Description = string.IsNullOrWhiteSpace(model.Description)
                ? null
                : model.Description.Trim();

            _context.ActivityLogs.Add(CreateWorkspaceActivity(
                workspaceId: workspace.Id,
                entityId: workspace.Id,
                userId: user.Id,
                actionType: ActivityActionType.Updated,
                description: $"Workspace '{workspace.Name}' was updated."));

            await _context.SaveChangesAsync();

            return RedirectToAction(
                nameof(Details),
                new { id = workspace.Id });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(int id)
        {
            if (!ModelState.IsValid || id <= 0) return BadRequest();
            try
            {
                await using var transaction = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable);
                var user = await _workspaceAccess.GetCurrentUserAsync();
                if (user is null) return Challenge();
                var access = await _workspaceAccess.GetAccessAsync(id);
                if (access is null) return NotFound();
                if (!access.CanDelete) return Forbid();

                var workspace = await _context.WorkSpaces
                    .Include(workspace => workspace.Members)
                    .FirstOrDefaultAsync(workspace => workspace.Id == id && workspace.OwnerId == user.Id);

                if (workspace is null) return NotFound();

                var tasks = _context.Tasks.Where(task => task.projects.WorkspaceId == workspace.Id);
                var taskIds = tasks.Select(task => task.Id);
                var storageKeys = await _context.Attachments.Where(attachment => taskIds.Contains(attachment.TaskId))
                    .Select(attachment => attachment.StorageKey).ToListAsync();
                using var cleanup = _attachmentStorage.Track(storageKeys);
                // Both task-label foreign keys use NO ACTION. Remove the links before the tasks.
                await _context.TaskLabels.Where(link => taskIds.Contains(link.TaskId)).ExecuteDeleteAsync();
                // Task cascades clear task dependents before the workspace deletes columns and custom fields.
                await tasks.ExecuteDeleteAsync();

                // Keep the deletion event even after the workspace is removed.
                _context.ActivityLogs.Add(CreateWorkspaceActivity(
                    workspaceId: null,
                    entityId: workspace.Id,
                    userId: user.Id,
                    actionType: ActivityActionType.Deleted,
                    description: $"Workspace '{workspace.Name}' was deleted."));

                foreach (var member in workspace.Members.ToList())
                {
                    if (await _userManager.IsInRoleAsync(member, SystemRoles.Admin))
                    {
                        var role = await SystemRoles.SetRoleAsync(_userManager, member, SystemRoles.User);
                        if (!role.Succeeded)
                            throw new InvalidOperationException(
                                $"Could not revoke Admin for user {member.Id}: {string.Join(", ", role.Errors.Select(error => error.Code))}");
                    }
                    member.WorkspaceId = null;
                }

                _context.WorkSpaces.Remove(workspace);
                await _context.SaveChangesAsync();
                // Same transaction: the owner loses the Owner role together with their last workspace.
                var ownerRole = await SystemRoles.RemoveOwnerRoleIfNoWorkspacesAsync(_userManager, _context, user);
                if (!ownerRole.Succeeded)
                    throw new InvalidOperationException(
                        $"Could not revoke Owner for user {user.Id}: {string.Join(", ", ownerRole.Errors.Select(error => error.Code))}");
                await transaction.CommitAsync();
                if (cleanup is not null)
                {
                    cleanup.Dispose();
                    await _attachmentStorage.ReconcileAsync(_context, cleanup.MarkerPath);
                }
            }
            catch (Exception exception) when (exception is DbUpdateException or DbException or IOException
                or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                _logger.LogError(exception, "Unable to delete workspace {WorkspaceId}.", id);
                TempData["WorkspaceError"] = "The workspace could not be deleted. Try again or contact your administrator if the problem continues.";
                return RedirectToAction(nameof(Index));
            }

            _workspaceAccess.ForgetSelectionIfMatches(id);

            return RedirectToAction(nameof(Index));
        }

        private static ActivityLog CreateWorkspaceActivity(
            int? workspaceId,
            int entityId,
            int userId,
            ActivityActionType actionType,
            string description)
        {
            return new ActivityLog
            {
                WorkspaceId = workspaceId,
                UserId = userId,
                ActorType = ActivityActorType.User,
                EntityType = ActivityEntityType.Workspace,
                EntityId = entityId,
                ActionType = actionType,
                Description = description
            };
        }
    }
}
