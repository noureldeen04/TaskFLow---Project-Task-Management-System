using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Context;
using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Models.Enums;
using TaskFlow_Project_Managment_System.Models.ViewModels;

namespace TaskFlow_Project_Managment_System.Controllers
{
    public class TeamsController : Controller
    {
        private readonly WorkFlowContext _context;

        public TeamsController(WorkFlowContext context)
        {
            _context = context;
        }

        [HttpGet]
        public async Task<IActionResult> Create(int workspaceId)
        {
            var workspace = await _context.WorkSpaces
                .AsNoTracking()
                .FirstOrDefaultAsync(workspace =>
                    workspace.Id == workspaceId &&
                    workspace.OwnerId == 1);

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
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var workspace = await _context.WorkSpaces
                .FirstOrDefaultAsync(workspace =>
                    workspace.Id == model.WorkspaceId &&
                    workspace.OwnerId == 1);

            if (workspace == null)
            {
                return NotFound();
            }

            var team = new Team
            {
                Name = model.Name.Trim(),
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
            var team = await _context.Teams
                .Include(team => team.Workspace)
                .AsNoTracking()
                .FirstOrDefaultAsync(team =>
                    team.Id == id &&
                    team.Workspace.OwnerId == 1);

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
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var team = await _context.Teams
                .Include(team => team.Workspace)
                .FirstOrDefaultAsync(team =>
                    team.Id == model.Id &&
                    team.Workspace.OwnerId == 1);

            if (team == null)
            {
                return NotFound();
            }

            team.Name = model.Name.Trim();
            team.Description = string.IsNullOrWhiteSpace(model.Description)
                ? null
                : model.Description.Trim();

            _context.ActivityLogs.Add(CreateActivityLog(
                workspaceId: team.WorkspaceId,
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
            var team = await _context.Teams
                .Include(team => team.Workspace)
                .FirstOrDefaultAsync(team =>
                    team.Id == id &&
                    team.Workspace.OwnerId == 1);

            if (team == null)
            {
                return NotFound();
            }

            var workspaceId = team.WorkspaceId;
            var teamName = team.Name;

            _context.ActivityLogs.Add(CreateActivityLog(
                workspaceId: workspaceId,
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
        public async Task<IActionResult> AddMember(AddTeamMemberViewModel model)
        {
            if (!ModelState.IsValid)
            {
                TempData["TeamMemberError"] =
                    "Please select a valid team member.";

                return RedirectToAction(
                    "Details",
                    "WorkSpace",
                    new { id = model.WorkspaceId });
            }

            var workspace = await _context.WorkSpaces
                .AsNoTracking()
                .FirstOrDefaultAsync(workspace =>
                    workspace.Id == model.WorkspaceId &&
                    workspace.OwnerId == 1);

            if (workspace == null)
            {
                return NotFound();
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

            var user = await _context.Users
                .AsNoTracking()
                .FirstOrDefaultAsync(user =>
                    user.Id == model.UserId &&
                    user.WorkspaceId == workspace.Id);

            if (user == null)
            {
                TempData["TeamMemberError"] =
                    "The selected user is not a member of this Workspace.";

                return RedirectToAction(
                    "Details",
                    "WorkSpace",
                    new { id = workspace.Id });
            }

            var alreadyMember = team.TeamMembers
                .Any(teamMember => teamMember.UserId == user.Id);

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
                UserId = user.Id,
                JoinedAt = DateTime.UtcNow
            };

            _context.TeamMembers.Add(teamMember);

            _context.ActivityLogs.Add(CreateActivityLog(
                workspaceId: workspace.Id,
                entityType: ActivityEntityType.Team,
                entityId: team.Id,
                actionType: ActivityActionType.Added,
                description: $"{user.FullName} was added to Team '{team.Name}'."));

            await _context.SaveChangesAsync();

            TempData["TeamMemberSuccess"] =
                $"{user.FullName} was added to the Team.";

            return RedirectToAction(
                "Details",
                "WorkSpace",
                new { id = workspace.Id });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RemoveMember(int teamId, int userId)
        {
            var team = await _context.Teams
                .Include(team => team.Workspace)
                .Include(team => team.TeamMembers)
                .FirstOrDefaultAsync(team =>
                    team.Id == teamId &&
                    team.Workspace.OwnerId == 1);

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

            var user = await _context.Users
                .AsNoTracking()
                .FirstOrDefaultAsync(user => user.Id == userId);

            var memberName = user?.FullName ?? "The user";
            var workspaceId = team.WorkspaceId;
            var teamName = team.Name;

            _context.TeamMembers.Remove(teamMember);

            _context.ActivityLogs.Add(CreateActivityLog(
                workspaceId: workspaceId,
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

        private static ActivityLog CreateActivityLog(
            int? workspaceId,
            ActivityEntityType entityType,
            int entityId,
            ActivityActionType actionType,
            string description)
        {
            return new ActivityLog
            {
                WorkspaceId = workspaceId,
                UserId = 1,
                ActorType = ActivityActorType.User,
                EntityType = entityType,
                EntityId = entityId,
                ActionType = actionType,
                Description = description
            };
        }
    }
}