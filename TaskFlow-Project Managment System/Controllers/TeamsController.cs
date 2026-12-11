using System.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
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
    public class TeamsController : Controller
    {
        private readonly WorkFlowContext _context;
        private readonly WorkspaceAccessService _workspaceAccess;

        public TeamsController(WorkFlowContext context, WorkspaceAccessService workspaceAccess)
        {
            _context = context;
            _workspaceAccess = workspaceAccess;
        }

        [HttpGet]
        public async Task<IActionResult> Create(int workspaceId)
        {
            var currentUser = await _workspaceAccess.GetCurrentUserAsync();
            if (currentUser is null)
            {
                return Challenge();
            }

            var workspace = await FindManagedWorkspaceAsync(workspaceId);

            if (workspace == null)
            {
                return NotFound();
            }

            var model = new CreateTeamViewModel
            {
                WorkspaceId = workspaceId
            };

            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(CreateTeamViewModel model)
        {
            var currentUser = await _workspaceAccess.GetCurrentUserAsync();
            if (currentUser is null)
            {
                return Challenge();
            }

            var workspace = await FindManagedWorkspaceAsync(model.WorkspaceId);

            if (workspace == null)
            {
                return NotFound();
            }
            if (!ModelState.IsValid) return View(model);

            // Check if a Team with the same name already exists
            // inside the same Workspace.

            var teamName = model.Name.Trim();

            var teamExists = await _context.Teams.AnyAsync(team =>
                team.WorkspaceId == workspace.Id &&
                team.Name == teamName);

            if (teamExists)
            {
                ModelState.AddModelError(
                    nameof(model.Name),
                    "A team with this name already exists in this workspace.");

                return View(model);
            }

            var team = new Team
            {
                Name = teamName,

                Description = string.IsNullOrWhiteSpace(model.Description)
                    ? null
                    : model.Description.Trim(),

                WorkspaceId = workspace.Id,
                Workspace = workspace
            };

            _context.Teams.Add(team);
            await _context.SaveChangesAsync();

            _context.ActivityLogs.Add(CreateActivityLog(
                workspaceId: workspace.Id,
                userId: currentUser.Id,
                entityType: ActivityEntityType.Team,
                entityId: team.Id,
                actionType: ActivityActionType.Created,
                description: $"Team '{team.Name}' was created."));

            await _context.SaveChangesAsync();

            return RedirectToAction(
                "Details",
                "WorkSpace",
                new { id = workspace.Id });
        }

        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var currentUser = await _workspaceAccess.GetCurrentUserAsync();
            if (currentUser is null)
            {
                return Challenge();
            }

            var team = await (await ManagedTeamsAsync())
                .Include(team => team.Workspace)
                .AsNoTracking()
                .FirstOrDefaultAsync(team => team.Id == id);

            if (team == null)
            {
                return NotFound();
            }

            var model = new EditTeamViewModel
            {
                Id = team.Id,
                WorkspaceId = team.WorkspaceId,
                Name = team.Name,
                Description = team.Description
            };

            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(EditTeamViewModel model)
        {
            var currentUser = await _workspaceAccess.GetCurrentUserAsync();
            if (currentUser is null)
            {
                return Challenge();
            }

            var team = await (await ManagedTeamsAsync())
                .Include(team => team.Workspace)
                .FirstOrDefaultAsync(team => team.Id == model.Id);

            if (team == null)
            {
                return NotFound();
            }
            if (!ModelState.IsValid) return View(model);

            var teamName = model.Name.Trim();

            // Check for another Team with the same name
            // in the same Workspace, excluding the current Team.

            var teamExists = await _context.Teams.AnyAsync(existingTeam =>
                existingTeam.WorkspaceId == team.WorkspaceId &&
                existingTeam.Id != team.Id &&
                existingTeam.Name == teamName);

            if (teamExists)
            {
                ModelState.AddModelError(
                    nameof(model.Name),
                    "A team with this name already exists in this workspace.");

                model.WorkspaceId = team.WorkspaceId;

                return View(model);
            }

            team.Name = teamName;

            team.Description = string.IsNullOrWhiteSpace(model.Description)
                ? null
                : model.Description.Trim();

            _context.ActivityLogs.Add(CreateActivityLog(
                workspaceId: team.WorkspaceId,
                userId: currentUser.Id,
                entityType: ActivityEntityType.Team,
                entityId: team.Id,
                actionType: ActivityActionType.Updated,
                description: $"Team '{team.Name}' was updated."));

            await _context.SaveChangesAsync();

            return RedirectToAction(
                "Details",
                "WorkSpace",
                new { id = team.WorkspaceId });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var currentUser = await _workspaceAccess.GetCurrentUserAsync();
            if (currentUser is null)
            {
                return Challenge();
            }

            var team = await (await ManagedTeamsAsync())
                .Include(team => team.Workspace)
                .FirstOrDefaultAsync(team => team.Id == id);

            if (team == null)
            {
                return NotFound();
            }

            var workspaceId = team.WorkspaceId;
            var teamName = team.Name;

            _context.ActivityLogs.Add(CreateActivityLog(
                workspaceId: workspaceId,
                userId: currentUser.Id,
                entityType: ActivityEntityType.Team,
                entityId: team.Id,
                actionType: ActivityActionType.Deleted,
                description: $"Team '{teamName}' was deleted."));

            _context.Teams.Remove(team);

            await _context.SaveChangesAsync();

            return RedirectToAction(
                "Details",
                "WorkSpace",
                new { id = workspaceId });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddMember(
            AddTeamMemberViewModel model)
        {
            await using var transaction = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var currentUser = await _workspaceAccess.GetCurrentUserAsync();
            if (currentUser is null)
            {
                return Challenge();
            }

            var workspace = await FindManagedWorkspaceAsync(model.WorkspaceId);

            if (workspace == null)
            {
                return NotFound();
            }
            if (!ModelState.IsValid)
            {
                TempData["TeamMemberError"] = "Please select a valid team member.";
                return RedirectToAction("Details", "WorkSpace", new { id = workspace.Id });
            }

            var team = await _context.Teams
                .Include(team => team.TeamMembers)
                .FirstOrDefaultAsync(team =>
                    team.Id == model.TeamId &&
                    team.WorkspaceId == workspace.Id);

            if (team == null)
            {
                return NotFound();
            }

            var memberUser = await _context.Users
                .AsNoTracking()
                .FirstOrDefaultAsync(user =>
                    user.Id == model.UserId &&
                    user.WorkspaceId == workspace.Id);

            if (memberUser == null)
            {
                TempData["TeamMemberError"] =
                    "The selected user is not a member of this Workspace.";

                return RedirectToAction(
                    "Details",
                    "WorkSpace",
                    new { id = workspace.Id });
            }

            var alreadyMember = team.TeamMembers
                .Any(teamMember => teamMember.UserId == memberUser.Id);

            if (alreadyMember)
            {
                TempData["TeamMemberError"] =
                    "This user is already a member of the Team.";

                return RedirectToAction(
                    "Details",
                    "WorkSpace",
                    new { id = workspace.Id });
            }

            var teamMember = new TeamMember
            {
                TeamId = team.Id,
                UserId = memberUser.Id,
                JoinedAt = DateTime.UtcNow
            };

            _context.TeamMembers.Add(teamMember);

            _context.ActivityLogs.Add(CreateActivityLog(
                workspaceId: workspace.Id,
                userId: currentUser.Id,
                entityType: ActivityEntityType.Team,
                entityId: team.Id,
                actionType: ActivityActionType.Added,
                description: $"{memberUser.FullName} was added to Team '{team.Name}'."));

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            TempData["TeamMemberSuccess"] =
                $"{memberUser.FullName} was added to the Team.";

            return RedirectToAction(
                "Details",
                "WorkSpace",
                new { id = workspace.Id });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RemoveMember(
            int teamId, int userId)
        {
            var currentUser = await _workspaceAccess.GetCurrentUserAsync();
            if (currentUser is null)
            {
                return Challenge();
            }

            var team = await (await ManagedTeamsAsync())
                .Include(team => team.Workspace)
                .Include(team => team.TeamMembers)
                .FirstOrDefaultAsync(team => team.Id == teamId);

            if (team == null)
            {
                return NotFound();
            }

            var teamMember = team.TeamMembers
                .FirstOrDefault(member => member.UserId == userId);

            if (teamMember == null)
            {
                return NotFound();
            }

            var memberUser = await _context.Users
                .AsNoTracking()
                .FirstOrDefaultAsync(user => user.Id == userId);

            var memberName = memberUser?.FullName ?? "The user";
            var workspaceId = team.WorkspaceId;
            var teamName = team.Name;

            _context.TeamMembers.Remove(teamMember);

            _context.ActivityLogs.Add(CreateActivityLog(
                workspaceId: workspaceId,
                userId: currentUser.Id,
                entityType: ActivityEntityType.Team,
                entityId: team.Id,
                actionType: ActivityActionType.Removed,
                description: $"{memberName} was removed from Team '{teamName}'."));

            await _context.SaveChangesAsync();

            TempData["TeamMemberSuccess"] =
                $"{memberName} was removed from the Team.";

            return RedirectToAction(
                "Details",
                "WorkSpace",
                new { id = workspaceId });
        }

        private async Task<WorkSpace?> FindManagedWorkspaceAsync(int workspaceId) =>
            await (await _workspaceAccess.QueryManageableWorkspacesAsync())
                .FirstOrDefaultAsync(workspace => workspace.Id == workspaceId);

        private async Task<IQueryable<Team>> ManagedTeamsAsync()
        {
            var workspaces = await _workspaceAccess.QueryManageableWorkspacesAsync();
            return _context.Teams.Where(team => workspaces.Any(workspace => workspace.Id == team.WorkspaceId));
        }

        private static ActivityLog CreateActivityLog(
            int? workspaceId,
            int userId,
            ActivityEntityType entityType,
            int entityId,
            ActivityActionType actionType,
            string description)
        {
            return new ActivityLog
            {
                WorkspaceId = workspaceId,
                UserId = userId,
                ActorType = ActivityActorType.User,
                EntityType = entityType,
                EntityId = entityId,
                ActionType = actionType,
                Description = description
            };
        }
    }
}
