using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Models.ViewModels;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow_Project_Managment_System.Controllers
{
    [Authorize]
    public class ProjectController : Controller
    {
        private readonly ProjectBL _projects;
        private readonly WorkFlowContext _context;
        private readonly ILogger<ProjectController> _logger;
        private readonly UserManager<User> _userManager;

        public ProjectController(ProjectBL projects, ILogger<ProjectController> logger, UserManager<User> userManager)
        {
            _projects = projects;
            _context = context;
            _logger = logger;
            _userManager = userManager;
        }

        [HttpGet]
        public async Task<IActionResult> Index(
            int? workspaceId,
            bool archived = false)
        {
            if (!workspaceId.HasValue &&
                Request.Cookies.TryGetValue(
                    "SelectedWorkspaceId",
                    out var cookieWorkspaceIdText) &&
                int.TryParse(cookieWorkspaceIdText, out var cookieWorkspaceId))
            {
                workspaceId = cookieWorkspaceId;
            }

            ViewData["WorkspaceId"] = workspaceId;
            ViewData["Archived"] = archived;

            try
            {
                if (workspaceId.HasValue)
                {
                    var workspaceExists = await _context.WorkSpaces
                        .AsNoTracking()
                        .AnyAsync(workspace =>
                            workspace.Id == workspaceId.Value &&
                            workspace.OwnerId == 1);

                    if (!workspaceExists)
                    {
                        return NotFound();
                    }
                }

                var projectsQuery = _context.Projects
                    .AsNoTracking()
                    .Where(project => project.IsArchived == archived);

                if (workspaceId.HasValue)
                {
                    projectsQuery = projectsQuery.Where(project =>
                        project.WorkspaceId == workspaceId.Value);
                }

                var projects = await projectsQuery
                    .OrderByDescending(project => project.CreatedAt)
                    .Select(project => new ProjectListItemViewModel
                    {
                        Id = project.Id,
                        Name = project.Name,
                        Description = project.Description,
                        Template = project.Template,
                        CreatedAt = project.CreatedAt
                    })
                    .ToListAsync();

                return View(projects);
            }
            catch (Exception exception)
            {
                _logger.LogError(
                    exception,
                    "Unable to load {ProjectState} projects.",
                    archived ? "archived" : "active");

                ViewData["LoadError"] =
                    "Projects could not be loaded. Check the database connection and try again.";

                return View(Array.Empty<ProjectListItemViewModel>());
            }
        }

        [HttpGet]
        public async Task<IActionResult> Create()
        {
            var user = await _userManager.GetUserAsync(User);
            if (user is null) return Challenge();
            var model = new ProjectCreateViewModel();
            await PopulateChoicesAsync(model, user);
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(ProjectCreateViewModel model)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user is null) return Challenge();
            if (ModelState.IsValid)
            {
                try
                {
                    var result = await _projects.CreateAsync(model, user.Id);
                    if (result.ProjectId is int projectId)
                    {
                        return RedirectToAction(
                            nameof(Details),
                            new { id = projectId });
                    }

                    foreach (var error in result.Errors)
                    {
                        ModelState.AddModelError(error.Key, error.Value);
                    }
                }
                catch (Exception exception)
                {
                    _logger.LogError(
                        exception,
                        "Unable to validate project selections.");

                    ModelState.AddModelError(
                        string.Empty,
                        "Project details could not be verified. Check the database connection and try again.");
                }
            }
            if (!ModelState.IsValid) { await PopulateChoicesAsync(model, user); return View(model); }
            await PopulateChoicesAsync(model, user);
            return View(model);
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            try
            {
                var project = await _projects.GetDetailsAsync(id);

                if (project is null)
                {
                    return NotFound();
                }

                ViewData["ProjectId"] = id;
                return View(project);
            }
            catch (Exception exception)
            {
                _logger.LogError(
                    exception,
                    "Unable to load project {ProjectId}.",
                    id);

                TempData["ProjectError"] =
                    "Project details could not be loaded. Please try again.";

                return RedirectToAction(nameof(Index));
            }
        }

        [HttpGet]
        public async Task<IActionResult> Settings(int id)
        {
            try
            {
                var model = await _projects.GetSettingsAsync(id);

                if (model is null)
                {
                    return NotFound();
                }

                ViewData["ProjectId"] = id;
                await PopulateWorkspaceChoicesAsync(model);
                return View(model);
            }
            catch (Exception exception)
            {
                _logger.LogError(
                    exception,
                    "Unable to load settings for project {ProjectId}.",
                    id);

                return NotFound();
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Settings(
            int id,
            ProjectSettingsViewModel model)
        {
            if (id != model.Id)
            {
                return BadRequest();
            }

            if (ModelState.IsValid)
            {
                try
                {
                    var result = await _projects.UpdateSettingsAsync(id, model);

                    if (result.NotFound)
                    {
                        return NotFound();
                    }

                    foreach (var error in result.Errors)
                    {
                        ModelState.AddModelError(error.Key, error.Value);
                    }

                    if (result.Updated)
                    {
                        TempData["ProjectSettingsSuccess"] =
                            "Project settings were saved.";

                        return RedirectToAction(nameof(Settings), new { id });
                    }
                }
                catch (Exception exception)
                {
                    _logger.LogError(
                        exception,
                        "Unable to update settings for project {ProjectId}.",
                        id);

                    ModelState.AddModelError(
                        string.Empty,
                        "Project settings could not be saved. Check the database connection and try again.");
                }
            }

            model.Id = id;
            ViewData["ProjectId"] = id;
            await PopulateWorkspaceChoicesAsync(model);
            return View(model);
        }

        [HttpGet]
        public async Task<IActionResult> Permissions(int id, bool edit = false)
        {
            var model = await _projects.GetPermissionsAsync(id);

            if (model is null)
            {
                return NotFound();
            }

            model.IsEditing = edit;
            ViewData["ProjectId"] = id;
            ViewData["Title"] = $"{model.ProjectName} permissions";

            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Permissions(
            int id,
            ProjectPermissionsViewModel model)
        {
            if (id != model.ProjectId)
            {
                return BadRequest();
            }

            if (ModelState.IsValid)
            {
                try
                {
                    var result = await _projects.SavePermissionsAsync(id, model);

                    if (result.NotFound)
                    {
                        return NotFound();
                    }

                    foreach (var error in result.Errors)
                    {
                        ModelState.AddModelError(error.Key, error.Value);
                    }

                    if (result.Saved)
                    {
                        TempData["ProjectPermissionsSuccess"] =
                            "Permission configuration was saved.";

                        return RedirectToAction(nameof(Permissions), new { id });
                    }
                }
                catch (Exception exception)
                {
                    _logger.LogError(
                        exception,
                        "Unable to save permissions for project {ProjectId}.",
                        id);

                    ModelState.AddModelError(
                        string.Empty,
                        "Permission configuration could not be saved. Check the database connection and try again.");
                }
            }

            var current = await _projects.GetPermissionsAsync(id);

            if (current is null)
            {
                return NotFound();
            }

            model.ProjectName = current.ProjectName;
            model.IsEditing = true;
            model.IsPersisted = current.IsPersisted;

            ViewData["ProjectId"] = id;
            ViewData["Title"] = $"{model.ProjectName} permissions";

            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Archive(int id)
        {
            try
            {
                var user = await _userManager.GetUserAsync(User);
                if (user is null) return Challenge();
                if (!await _projects.ArchiveAsync(id, user.Id)) return NotFound();
                TempData["ProjectSuccess"] = "Project archived.";
                return RedirectToAction(nameof(Index));
            }
            catch (Exception exception)
            {
                _logger.LogError(
                    exception,
                    "Unable to archive project {ProjectId}.",
                    id);

                TempData["ProjectError"] =
                    "The project could not be archived. Please try again.";

                return RedirectToAction(nameof(Details), new { id });
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Restore(int id)
        {
            try
            {
                if (!await _projects.RestoreAsync(id))
                {
                    return NotFound();
                }

                TempData["ProjectSuccess"] = "Project restored.";
            }
            catch (Exception exception)
            {
                _logger.LogError(
                    exception,
                    "Unable to restore project {ProjectId}.",
                    id);

                TempData["ProjectError"] =
                    "The project could not be restored. Please try again.";
            }

            return RedirectToAction(nameof(Index), new { archived = false });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            try
            {
                if (!await _projects.DeleteAsync(id))
                {
                    return NotFound();
                }

                TempData["ProjectSuccess"] = "Project permanently deleted.";
                return RedirectToAction(nameof(Index));
            }
            catch (Exception exception)
            {
                _logger.LogError(
                    exception,
                    "Unable to delete project {ProjectId}.",
                    id);

                TempData["ProjectError"] =
                    "The project could not be deleted because related data could not be safely removed. No shared users or workspaces were deleted.";

                return RedirectToAction(nameof(Details), new { id });
            }
        }

        private async Task PopulateChoicesAsync(ProjectCreateViewModel model, User user)
        {
            model.CreatorName = user.FullName;

            try
            {
                model.Workspaces = await _projects.GetWorkspaceChoicesAsync();

                // Keep this only if the Project Create view
                // still uses the Users collection.
                model.Users = await _projects.GetUserChoicesAsync();
            }
            catch (Exception exception)
            {
                _logger.LogError(
                    exception,
                    "Unable to load project creation choices for user {UserId}.",
                    user.Id);

                ModelState.AddModelError(
                    string.Empty,
                    "Workspace options could not be loaded. Check the database connection and try again.");

                model.Workspaces = [];
                model.Users = [];
            }
        }

        private async Task PopulateWorkspaceChoicesAsync(
            ProjectSettingsViewModel model)
        {
            try
            {
                model.Workspaces = await _projects.GetWorkspaceChoicesAsync();
            }
            catch (Exception exception)
            {
                _logger.LogError(
                    exception,
                    "Unable to load workspace choices for project {ProjectId}.",
                    model.Id);

                ModelState.AddModelError(
                    string.Empty,
                    "Workspace options could not be loaded. Check the database connection and try again.");

                model.Workspaces = [];
            }
        }
    }
}