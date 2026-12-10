using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Context;
using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Models.Enums;
using TaskFlow_Project_Managment_System.Models.ViewModels;

namespace TaskFlow_Project_Managment_System.Services
{
    using TaskState = TaskFlow_Project_Managment_System.Models.Enums.TaskStatus.Taskstatus;

    public class ProjectBL
    {
        private readonly WorkFlowContext _context;
        private readonly WorkspaceAccessService _workspaceAccess;
        private readonly AttachmentStorage _attachmentStorage;
        private Task<WorkspaceAccess?>? _selectedAccess;

        public ProjectBL(WorkFlowContext context, WorkspaceAccessService workspaceAccess, AttachmentStorage attachmentStorage)
        {
            _context = context;
            _workspaceAccess = workspaceAccess;
            _attachmentStorage = attachmentStorage;
        }

        public Task<WorkspaceAccess?> GetSelectedAccessAsync() =>
            _selectedAccess ??= ResolveSelectedAccessAsync();

        private async Task<WorkspaceAccess?> ResolveSelectedAccessAsync() =>
            await _workspaceAccess.GetSelectedWorkspaceIdAsync() is int workspaceId
                ? await _workspaceAccess.GetAccessAsync(workspaceId)
                : null;

        private async Task<IQueryable<Project>> QuerySelectedProjectsAsync(bool requireManagement = false)
        {
            var access = await GetSelectedAccessAsync();
            if (access is null || (requireManagement && !access.IsOwnerOrAdmin))
                return _context.Projects.Where(project => false);

            return _context.Projects.Where(project => project.WorkspaceId == access.WorkspaceId);
        }

        public async Task<List<ProjectListItemViewModel>> GetProjectsAsync(bool archived)
        {
            var access = await GetSelectedAccessAsync();
            if (access is null) return [];

            var currentUserId = await _workspaceAccess.GetCurrentUserIdAsync();

            return await (await QuerySelectedProjectsAsync()).AsNoTracking()
                .Include(project => project.PermissionSettings)
                .Where(project => project.IsArchived == archived &&
                    (project.PermissionSettings == null ||
                     project.PermissionSettings.ViewAccess == ProjectAccessLevel.WorkspaceMembers ||
                     project.CreatedByUserId == currentUserId))
                .OrderByDescending(project => project.CreatedAt)
                .Select(project => new ProjectListItemViewModel
                {
                    Id = project.Id, Name = project.Name, Description = project.Description,
                    Template = project.Template, CreatedAt = project.CreatedAt, IsArchived = project.IsArchived
                }).ToListAsync();
        }

        public async Task<string?> GetSelectedWorkspaceNameAsync()
        {
            var access = await GetSelectedAccessAsync();
            if (access?.IsOwnerOrAdmin != true) return null;

            return await (await _workspaceAccess.QueryAccessibleWorkspacesAsync())
                .Where(workspace => workspace.Id == access.WorkspaceId)
                .Select(workspace => workspace.Name)
                .FirstOrDefaultAsync();
        }

        public async Task<bool> CanManageProjectAsync(int projectId)
        {
            var access = await GetSelectedAccessAsync();
            if (access is null || !access.IsOwnerOrAdmin) return false;

            var currentUserId = await _workspaceAccess.GetCurrentUserIdAsync();
            var project = await _context.Projects
                .Include(p => p.PermissionSettings)
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == projectId && p.WorkspaceId == access.WorkspaceId);

            if (project is null) return false;

            var editAccess = project.PermissionSettings?.EditAccess ?? ProjectAccessLevel.ProjectCreatorOnly;
            if (editAccess == ProjectAccessLevel.ProjectCreatorOnly)
                return currentUserId == project.CreatedByUserId;

            return true;
        }

        public async Task<(int? ProjectId, IReadOnlyDictionary<string, string> Errors)> CreateAsync(ProjectCreateViewModel model)
        {
            var errors = new Dictionary<string, string>();
            var access = await GetSelectedAccessAsync();
            var creatorUserId = await _workspaceAccess.GetCurrentUserIdAsync();
            if (access?.IsOwnerOrAdmin != true || creatorUserId is null || model.WorkspaceId != access.WorkspaceId)
            {
                errors[nameof(model.WorkspaceId)] = "Create the project in the selected workspace.";
                return (null, errors);
            }

            if (!Enum.IsDefined(model.Template))
            {
                errors[nameof(model.Template)] = "Choose one of the available project templates.";
                return (null, errors);
            }

            var project = new Project
            {
                Name = model.Name.Trim(),
                Description = string.IsNullOrWhiteSpace(model.Description) ? null : model.Description.Trim(),
                Template = model.Template,
                CreatedAt = DateTime.UtcNow,
                WorkspaceId = access.WorkspaceId,
                CreatedByUserId = creatorUserId.Value,
                PermissionSettings = new ProjectPermissionSettings()
            };
            _context.Projects.Add(project);
            await _context.SaveChangesAsync();
            return (project.Id, errors);
        }

        public async Task<ProjectDetailsViewModel?> GetDetailsAsync(int id)
        {
            var access = await GetSelectedAccessAsync();
            if (access is null) return null;

            var currentUserId = await _workspaceAccess.GetCurrentUserIdAsync();

            var project = await _context.Projects
                .Include(p => p.PermissionSettings)
                .Include(p => p.workSpaces)
                .Include(p => p.Users)
                .Include(p => p.Boards)
                .Include(p => p.ProjectTasks)
                    .ThenInclude(t => t.BoardColumn)
                    .ThenInclude(c => c.Board)
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == id && p.WorkspaceId == access.WorkspaceId);

            if (project is null) return null;

            var viewAccess = project.PermissionSettings?.ViewAccess ?? ProjectAccessLevel.WorkspaceMembers;
            if (viewAccess == ProjectAccessLevel.ProjectCreatorOnly &&
                currentUserId != project.CreatedByUserId)
                return null;

            var activeTasks = project.ProjectTasks.Where(task =>
                !task.IsArchived && !task.BoardColumn.IsArchived && !task.BoardColumn.Board.IsArchived &&
                task.BoardColumn.Board.ProjectId == project.Id);

            return new ProjectDetailsViewModel
            {
                Id = project.Id,
                Name = project.Name,
                Description = project.Description,
                Template = project.Template,
                CreatedAt = project.CreatedAt,
                WorkspaceName = project.workSpaces.Name,
                CreatorName = project.Users.FullName,
                IsArchived = project.IsArchived,
                BoardCount = project.Boards.Count(board => !board.IsArchived),
                TaskCount = activeTasks.Count(task =>
                    (task.BoardColumn.Status == TaskState.ToDo || task.BoardColumn.Status == TaskState.InProgress ||
                     task.BoardColumn.Status == TaskState.Review || task.BoardColumn.Status == TaskState.Done)),
                CompletedTaskCount = activeTasks.Count(task => task.BoardColumn.Status == TaskState.Done),
                InProgressTaskCount = activeTasks.Count(task => task.BoardColumn.Status == TaskState.InProgress),
                PendingTaskCount = activeTasks.Count(task => task.BoardColumn.Status == TaskState.ToDo),
                ReviewTaskCount = activeTasks.Count(task => task.BoardColumn.Status == TaskState.Review)
            };
        }

        public async Task<ProjectSettingsViewModel?> GetSettingsAsync(int id) =>
            await (await QuerySelectedProjectsAsync(requireManagement: true)).AsNoTracking()
            .Where(item => item.Id == id).Select(item => new ProjectSettingsViewModel
            { Id = item.Id, Name = item.Name, Description = item.Description, WorkspaceId = item.WorkspaceId, WorkspaceName = item.workSpaces.Name })
            .FirstOrDefaultAsync();

        public async Task<(bool Updated, bool NotFound, IReadOnlyDictionary<string, string> Errors)> UpdateSettingsAsync(int id, ProjectSettingsViewModel model)
        {
            var errors = new Dictionary<string, string>();
            var projects = await QuerySelectedProjectsAsync(requireManagement: true);
            var project = await projects.FirstOrDefaultAsync(item => item.Id == id);
            if (project is null) return (false, true, errors);
            if (model.WorkspaceId != project.WorkspaceId)
            {
                errors[nameof(model.WorkspaceId)] = "A project must remain in its workspace.";
                return (false, false, errors);
            }

            project.Name = model.Name.Trim();
            project.Description = string.IsNullOrWhiteSpace(model.Description) ? null : model.Description.Trim();
            await _context.SaveChangesAsync();
            return (true, false, errors);
        }

        public async Task<ProjectPermissionsViewModel?> GetPermissionsAsync(int id) =>
            await (await QuerySelectedProjectsAsync(requireManagement: true)).AsNoTracking()
            .Where(project => project.Id == id).Select(project => new ProjectPermissionsViewModel
            {
                ProjectId = project.Id, ProjectName = project.Name, IsPersisted = project.PermissionSettings != null,
                ViewAccess = project.PermissionSettings == null ? ProjectAccessLevel.WorkspaceMembers : project.PermissionSettings.ViewAccess,
                EditAccess = project.PermissionSettings == null ? ProjectAccessLevel.ProjectCreatorOnly : project.PermissionSettings.EditAccess
            }).FirstOrDefaultAsync();

        public async Task<(bool Saved, bool NotFound, IReadOnlyDictionary<string, string> Errors)> SavePermissionsAsync(int id, ProjectPermissionsViewModel model)
        {
            var errors = new Dictionary<string, string>();
            if (!Enum.IsDefined(model.ViewAccess))
                errors[nameof(model.ViewAccess)] = "Choose a supported view access setting.";
            if (!Enum.IsDefined(model.EditAccess))
                errors[nameof(model.EditAccess)] = "Choose a supported edit access setting.";
            if (errors.Count > 0) return (false, false, errors);

            var projects = await QuerySelectedProjectsAsync(requireManagement: true);
            var project = await projects.Include(item => item.PermissionSettings).FirstOrDefaultAsync(item => item.Id == id);
            if (project is null) return (false, true, errors);
            var settings = project.PermissionSettings ?? new ProjectPermissionSettings { ProjectId = id };
            settings.ViewAccess = model.ViewAccess;
            settings.EditAccess = model.EditAccess;
            settings.UpdatedAt = DateTime.UtcNow;
            if (project.PermissionSettings is null) _context.ProjectPermissionSettings.Add(settings);
            await _context.SaveChangesAsync();
            return (true, false, errors);
        }

        public async Task<bool> ArchiveAsync(int id)
        {
            var userId = await _workspaceAccess.GetCurrentUserIdAsync();
            if (userId is null) return false;
            var projects = await QuerySelectedProjectsAsync(requireManagement: true);
            await using var transaction = await _context.Database.BeginTransactionAsync();
            var project = await projects.FirstOrDefaultAsync(item => item.Id == id);
            if (project is null) return false;
            if (project.IsArchived) return true;
            var archivedAt = DateTime.UtcNow;
            var boards = await _context.Boards.Where(board => board.ProjectId == id).ToListAsync();
            var boardIds = boards.Select(board => board.Id).ToList();
            var columns = await _context.BoardColumns.Where(column => boardIds.Contains(column.BoardId)).ToListAsync();
            var tasks = await _context.Tasks.Where(task => task.ProjectId == id).ToListAsync();
            project.IsArchived = true;
            project.ArchivedAt = archivedAt;
            project.ArchivedByUserId = userId;
            foreach (var board in boards.Where(board => !board.IsArchived)) { board.IsArchived = true; board.ArchivedAt = archivedAt; }
            foreach (var column in columns.Where(column => !column.IsArchived)) { column.IsArchived = true; column.ArchivedAt = archivedAt; }
            foreach (var task in tasks.Where(task => !task.IsArchived)) { task.IsArchived = true; task.ArchivedAt = archivedAt; task.ArchivedByUserId = userId; }
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
            return true;
        }

        public async Task<bool> RestoreAsync(int id)
        {
            var projects = await QuerySelectedProjectsAsync(requireManagement: true);
            await using var transaction = await _context.Database.BeginTransactionAsync();
            var project = await projects.FirstOrDefaultAsync(item => item.Id == id);
            if (project is null) return false;
            var cascadeTimestamp = project.ArchivedAt;
            if (cascadeTimestamp.HasValue)
            {
                var boards = await _context.Boards.Where(board => board.ProjectId == id && board.IsArchived && board.ArchivedAt == cascadeTimestamp).ToListAsync();
                var allBoardIds = await _context.Boards.Where(board => board.ProjectId == id).Select(board => board.Id).ToListAsync();
                var columns = await _context.BoardColumns.Where(column => allBoardIds.Contains(column.BoardId) && column.IsArchived && column.ArchivedAt == cascadeTimestamp).ToListAsync();
                var tasks = await _context.Tasks.Where(task => task.ProjectId == id && task.IsArchived && task.ArchivedAt == cascadeTimestamp).ToListAsync();
                foreach (var board in boards) { board.IsArchived = false; board.ArchivedAt = null; }
                foreach (var column in columns) { column.IsArchived = false; column.ArchivedAt = null; }
                foreach (var task in tasks) { task.IsArchived = false; task.ArchivedAt = null; task.ArchivedByUserId = null; }
            }
            project.IsArchived = false;
            project.ArchivedAt = null;
            project.ArchivedByUserId = null;
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
            return true;
        }

        public async Task<bool> DeleteAsync(int id)
        {
            var projects = await QuerySelectedProjectsAsync(requireManagement: true);
            await using var transaction = await _context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            var project = await projects.FirstOrDefaultAsync(item => item.Id == id);
            if (project is null) return false;

            // Clear no-action/restrict dependents first. All selected rows are owned by this project.
            var taskIds = _context.Tasks.Where(task => task.ProjectId == id).Select(task => task.Id);
            var storageKeys = await _context.Attachments.Where(attachment => taskIds.Contains(attachment.TaskId))
                .Select(attachment => attachment.StorageKey).ToListAsync();
            using var cleanup = _attachmentStorage.Track(storageKeys);
            _context.TaskLabels.RemoveRange(_context.TaskLabels.Where(link => taskIds.Contains(link.TaskId)));
            _context.TaskCustomFieldValues.RemoveRange(_context.TaskCustomFieldValues.Where(value => taskIds.Contains(value.TaskId)));
            await _context.SaveChangesAsync();

            _context.Tasks.RemoveRange(_context.Tasks.Where(task => task.ProjectId == id));
            await _context.SaveChangesAsync();
            _context.Labels.RemoveRange(_context.Labels.Where(label => label.ProjectId == id));
            _context.CustomFields.RemoveRange(_context.CustomFields.Where(field => field.ProjectId == id));
            await _context.SaveChangesAsync();

            _context.Boards.RemoveRange(_context.Boards.Where(board => board.ProjectId == id));
            await _context.SaveChangesAsync();
            _context.Projects.Remove(project);
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
            if (cleanup is not null)
            {
                cleanup.Dispose();
                await _attachmentStorage.ReconcileAsync(_context, cleanup.MarkerPath);
            }
            return true;
        }
    }
}
