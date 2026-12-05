using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Context;
using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Models.Enums;
using TaskFlow_Project_Managment_System.Models.ViewModels;

namespace TaskFlow_Project_Managment_System.Controllers
{
    [Authorize]
    public class WorkSpaceController : Controller
    {
        private readonly WorkFlowContext _context;
        private readonly UserManager<User> _userManager;

        public WorkSpaceController(WorkFlowContext context, UserManager<User> userManager)
        {
            _context = context;
            _userManager = userManager;
        }

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            var user = await _userManager.GetUserAsync(User);
            if (user is null) return Challenge();

            var workspaces = await _context.WorkSpaces
                .AsNoTracking()
                .Where(workspace => workspace.OwnerId == user.Id || workspace.Id == user.WorkspaceId)
                .Include(workspace => workspace.Teams)
                .Include(workspace => workspace.Projects)
                .OrderByDescending(workspace => workspace.CreatedAt)
                .ToListAsync();

            return View(workspaces);
        }

        [HttpGet]
        public async Task<IActionResult> Select(int id)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user is null) return Challenge();

            var workspaceExists = await _context.WorkSpaces
                .AsNoTracking()
                .AnyAsync(workspace =>
                    workspace.Id == id &&
                    (workspace.OwnerId == user.Id || workspace.Id == user.WorkspaceId));

            if (!workspaceExists)
            {
                return NotFound();
            }

            Response.Cookies.Append(
                "SelectedWorkspaceId",
                id.ToString(),
                new CookieOptions
                {
                    Expires = DateTimeOffset.UtcNow.AddDays(30),
                    HttpOnly = true,
                    IsEssential = true,
                    SameSite = SameSiteMode.Lax,
                    Secure = Request.IsHttps,
                    Path = "/"
                });

            return RedirectToAction(nameof(Details), new { id });
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user is null) return Challenge();

            var workspace = await _context.WorkSpaces
                .AsNoTracking()
                .Include(workspace => workspace.Members)
                .Include(workspace => workspace.Projects)
                .Include(workspace => workspace.Teams)
                    .ThenInclude(team => team.TeamMembers)
                        .ThenInclude(teamMember => teamMember.User)
                .Include(workspace => workspace.ActivityLogs)
                    .ThenInclude(activity => activity.User)
                .FirstOrDefaultAsync(workspace =>
                    workspace.Id == id &&
                    (workspace.OwnerId == user.Id || workspace.Id == user.WorkspaceId));

            if (workspace == null)
            {
                return NotFound();
            }

            return View(workspace);
        }

        [HttpGet]
        public async Task<IActionResult> Create()
        {
            if (await _userManager.GetUserAsync(User) is null) return Challenge();
            return View(new CreateWorkspaceViewModel());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(CreateWorkspaceViewModel model)
        {
            if (!ModelState.IsValid)
            {
                TempData["WorkspaceError"] =
                    "Please enter a valid Workspace name and description.";

                return RedirectToAction(nameof(Index));
            }

            var user = await _userManager.GetUserAsync(User);
            if (user is null) return Challenge();

            var workspace = new WorkSpace
            {
                Name = model.Name.Trim(),
                Description = string.IsNullOrWhiteSpace(model.Description)
                    ? null
                    : model.Description.Trim(),
                OwnerId = user.Id
            };

            await using var transaction = await _context.Database.BeginTransactionAsync();
            _context.WorkSpaces.Add(workspace);
            await _context.SaveChangesAsync();

            if (!user.WorkspaceId.HasValue)
            {
                user.WorkspaceId = workspace.Id;
                user.WorkspaceRole = WorkspaceRole.Admin;
            }

            _context.ActivityLogs.Add(CreateWorkspaceActivity(
                workspaceId: workspace.Id,
                entityId: workspace.Id,
                userId: user.Id,
                actionType: ActivityActionType.Created,
                description: $"Workspace '{workspace.Name}' was created."));

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return RedirectToAction(nameof(Details), new { id = workspace.Id });
        }

        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user is null) return Challenge();

            var workspace = await _context.WorkSpaces
                .FirstOrDefaultAsync(workspace =>
                    workspace.Id == id &&
                    workspace.OwnerId == user.Id);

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
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var user = await _userManager.GetUserAsync(User);
            if (user is null) return Challenge();

            var workspace = await _context.WorkSpaces
                .FirstOrDefaultAsync(workspace =>
                    workspace.Id == model.Id &&
                    workspace.OwnerId == user.Id);

            if (workspace == null)
            {
                return NotFound();
            }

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
            var user = await _userManager.GetUserAsync(User);
            if (user is null) return Challenge();

            var workspace = await _context.WorkSpaces
                .Include(workspace => workspace.Members)
                .FirstOrDefaultAsync(workspace =>
                    workspace.Id == id &&
                    workspace.OwnerId == user.Id);

            if (workspace == null)
            {
                return NotFound();
            }

            var deletedWorkspaceName = workspace.Name;

            // Keep the deletion event even after the workspace is removed.
            _context.ActivityLogs.Add(CreateWorkspaceActivity(
                workspaceId: null,
                entityId: workspace.Id,
                userId: user.Id,
                actionType: ActivityActionType.Deleted,
                description: $"Workspace '{deletedWorkspaceName}' was deleted."));

            foreach (var member in workspace.Members)
            {
                member.WorkspaceId = null;
            }

            _context.WorkSpaces.Remove(workspace);
            await _context.SaveChangesAsync();

            if (Request.Cookies.TryGetValue(
                    "SelectedWorkspaceId",
                    out var savedWorkspaceId) &&
                int.TryParse(savedWorkspaceId, out var selectedWorkspaceId) &&
                selectedWorkspaceId == id)
            {
                Response.Cookies.Delete(
                    "SelectedWorkspaceId",
                    new CookieOptions { Path = "/" });
            }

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
