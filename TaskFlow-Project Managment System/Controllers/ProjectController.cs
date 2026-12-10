using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using TaskFlow_Project_Managment_System.Models.ViewModels;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow_Project_Managment_System.Controllers
{
    [Authorize]
    public class ProjectController : Controller
    {
        private readonly ProjectBL _projects;
        private readonly ILogger<ProjectController> _logger;
        private readonly WorkspaceAccessService _workspaceAccess;

        public ProjectController(ProjectBL projects, ILogger<ProjectController> logger, WorkspaceAccessService workspaceAccess)
        {
            _projects = projects;
            _logger = logger;
            _workspaceAccess = workspaceAccess;
        }

        [HttpGet]
        public async Task<IActionResult> Index(
            int? workspaceId,
            bool archived = false)
        {
            if (!ModelState.IsValid) return BadRequest();
            ViewData["Archived"] = archived;

            try
            {
                if (await CheckWorkspaceAsync(requestedWorkspaceId: workspaceId) is { } denial) return denial;
                return View(await _projects.GetProjectsAsync(archived));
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
            if (await CheckWorkspaceAsync(requireManagement: true) is { } denial) return denial;
            var model = new ProjectCreateViewModel { WorkspaceId = (int)ViewData["WorkspaceId"]! };
            if (!await PopulateCreateDisplayAsync(model)) return NotFound();
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(ProjectCreateViewModel model)
        {
            if (await CheckWorkspaceAsync(requireManagement: true) is { } denial) return denial;
            if (model.WorkspaceId != (int)ViewData["WorkspaceId"]!) return BadRequest();
            if (ModelState.IsValid)
            {
                try
                {
                    var result = await _projects.CreateAsync(model);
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
            if (!await PopulateCreateDisplayAsync(model)) return NotFound();
            return View(model);
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            if (await CheckWorkspaceAsync() is { } denial) return denial;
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
            if (await CheckWorkspaceAsync(requireManagement: true) is { } denial) return denial;
            if (!await _projects.CanManageProjectAsync(id)) return Forbid();
            try
            {
                var model = await _projects.GetSettingsAsync(id);

                if (model is null)
                {
                    return NotFound();
                }

                ViewData["ProjectId"] = id;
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
            [FromRoute] int id,
            ProjectSettingsViewModel model)
        {
            if (await CheckWorkspaceAsync(requireManagement: true) is { } denial) return denial;
            if (!await _projects.CanManageProjectAsync(id)) return Forbid();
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

            var current = await _projects.GetSettingsAsync(id);
            if (current is null) return NotFound();

            model.WorkspaceId = current.WorkspaceId;
            model.WorkspaceName = current.WorkspaceName;
            // Render the validated workspace value while retaining any validation message.
            ModelState.SetModelValue(nameof(model.WorkspaceId), current.WorkspaceId, current.WorkspaceId.ToString());
            ViewData["ProjectId"] = id;
            return View(model);
        }

        [HttpGet]
        public async Task<IActionResult> Permissions(int id, bool edit = false)
        {
            if (await CheckWorkspaceAsync(requireManagement: true) is { } denial) return denial;
            if (!await _projects.CanManageProjectAsync(id)) return Forbid();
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
            [FromRoute] int id,
            ProjectPermissionsViewModel model)
        {
            if (await CheckWorkspaceAsync(requireManagement: true) is { } denial) return denial;
            if (!await _projects.CanManageProjectAsync(id)) return Forbid();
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
            if (await CheckWorkspaceAsync(requireManagement: true) is { } denial) return denial;
            if (!await _projects.CanManageProjectAsync(id)) return Forbid();
            try
            {
                if (!await _projects.ArchiveAsync(id)) return NotFound();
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
            if (await CheckWorkspaceAsync(requireManagement: true) is { } denial) return denial;
            if (!await _projects.CanManageProjectAsync(id)) return Forbid();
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
            if (await CheckWorkspaceAsync(requireManagement: true) is { } denial) return denial;
            if (!await _projects.CanManageProjectAsync(id)) return Forbid();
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

        private async Task<bool> PopulateCreateDisplayAsync(ProjectCreateViewModel model)
        {
            var workspaceName = await _projects.GetSelectedWorkspaceNameAsync();
            if (workspaceName is null) return false;

            model.WorkspaceName = workspaceName;
            model.CreatorName = (await _workspaceAccess.GetCurrentUserAsync())!.FullName;
            return true;
        }

        private async Task<IActionResult?> CheckWorkspaceAsync(
            bool requireManagement = false, int? requestedWorkspaceId = null)
        {
            if (await _workspaceAccess.GetCurrentUserIdAsync() is null) return Challenge();
            var access = await _projects.GetSelectedAccessAsync();

            if (requestedWorkspaceId is int requestedId && requestedId != access?.WorkspaceId &&
                (access is not null || await _workspaceAccess.GetAccessAsync(requestedId) is null))
                return NotFound();
            if (access is null) return RedirectToAction("Index", "WorkSpace");
            if (requireManagement && !access.IsOwnerOrAdmin) return Forbid();

            ViewData["WorkspaceId"] = access.WorkspaceId;
            ViewData["CanManageProjects"] = access.IsOwnerOrAdmin;
            return null;
        }
    }
}
