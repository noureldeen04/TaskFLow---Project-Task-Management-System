using Microsoft.AspNetCore.Mvc.Rendering;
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

        public ProjectBL(WorkFlowContext context) => _context = context;

        public Task<List<ProjectListItemViewModel>> GetProjectsAsync(bool archived) =>
            _context.Projects.AsNoTracking().Where(project => project.IsArchived == archived)
                .OrderByDescending(project => project.CreatedAt)
                .Select(project => new ProjectListItemViewModel
                {
                    Id = project.Id, Name = project.Name, Description = project.Description,
                    Template = project.Template, CreatedAt = project.CreatedAt, IsArchived = project.IsArchived
                }).ToListAsync();

        public Task<List<SelectListItem>> GetWorkspaceChoicesAsync() => _context.WorkSpaces.AsNoTracking()
            .OrderBy(workspace => workspace.Name)
            .Select(workspace => new SelectListItem(workspace.Name, workspace.Id.ToString())).ToListAsync();

        public Task<List<SelectListItem>> GetUserChoicesAsync() => _context.Users.AsNoTracking()
            .OrderBy(user => user.FullName)
            .Select(user => new SelectListItem($"{user.FullName} ({user.Email})", user.Id.ToString())).ToListAsync();

        public async Task<(int? ProjectId, IReadOnlyDictionary<string, string> Errors)> CreateAsync(ProjectCreateViewModel model)
        {
            var errors = new Dictionary<string, string>();
            if (!Enum.IsDefined(model.Template))
            {
                errors[nameof(model.Template)] = "Choose one of the available project templates.";
                return (null, errors);
            }

            if (!await _context.WorkSpaces.AnyAsync(workspace => workspace.Id == model.WorkspaceId))
                errors[nameof(model.WorkspaceId)] = "Choose an available workspace.";
            if (!await _context.Users.AnyAsync(user => user.Id == model.CreatedByUserId))
                errors[nameof(model.CreatedByUserId)] = "Choose an available project creator.";
            if (errors.Count > 0) return (null, errors);

            var project = new Project
            {
                Name = model.Name.Trim(),
                Description = string.IsNullOrWhiteSpace(model.Description) ? null : model.Description.Trim(),
                Template = model.Template,
                CreatedAt = DateTime.UtcNow,
                WorkspaceId = model.WorkspaceId,
                CreatedByUserId = model.CreatedByUserId,
                PermissionSettings = new ProjectPermissionSettings()
            };
            _context.Projects.Add(project);
            await _context.SaveChangesAsync();
            return (project.Id, errors);
        }

        public Task<ProjectDetailsViewModel?> GetDetailsAsync(int id) => _context.Projects.AsNoTracking()
            .Where(item => item.Id == id)
            .Select(item => new ProjectDetailsViewModel
            {
                Id = item.Id, Name = item.Name, Description = item.Description, Template = item.Template,
                CreatedAt = item.CreatedAt, WorkspaceName = item.workSpaces.Name, CreatorName = item.Users.FullName,
                IsArchived = item.IsArchived,
                BoardCount = item.Boards.Count(board => !board.IsArchived),
                TaskCount = item.ProjectTasks.Count(task => !task.IsArchived && !task.BoardColumn.IsArchived && !task.BoardColumn.Board.IsArchived &&
                    (task.BoardColumn.Status == TaskState.ToDo || task.BoardColumn.Status == TaskState.InProgress ||
                     task.BoardColumn.Status == TaskState.Review || task.BoardColumn.Status == TaskState.Done)),
                CompletedTaskCount = item.ProjectTasks.Count(task => !task.IsArchived && !task.BoardColumn.IsArchived && !task.BoardColumn.Board.IsArchived && task.BoardColumn.Status == TaskState.Done),
                InProgressTaskCount = item.ProjectTasks.Count(task => !task.IsArchived && !task.BoardColumn.IsArchived && !task.BoardColumn.Board.IsArchived && task.BoardColumn.Status == TaskState.InProgress),
                PendingTaskCount = item.ProjectTasks.Count(task => !task.IsArchived && !task.BoardColumn.IsArchived && !task.BoardColumn.Board.IsArchived && task.BoardColumn.Status == TaskState.ToDo),
                ReviewTaskCount = item.ProjectTasks.Count(task => !task.IsArchived && !task.BoardColumn.IsArchived && !task.BoardColumn.Board.IsArchived && task.BoardColumn.Status == TaskState.Review)
            }).FirstOrDefaultAsync();

        public Task<ProjectSettingsViewModel?> GetSettingsAsync(int id) => _context.Projects.AsNoTracking()
            .Where(item => item.Id == id).Select(item => new ProjectSettingsViewModel
            { Id = item.Id, Name = item.Name, Description = item.Description, WorkspaceId = item.WorkspaceId })
            .FirstOrDefaultAsync();

        public async Task<(bool Updated, bool NotFound, IReadOnlyDictionary<string, string> Errors)> UpdateSettingsAsync(int id, ProjectSettingsViewModel model)
        {
            var errors = new Dictionary<string, string>();
            if (!await _context.WorkSpaces.AnyAsync(workspace => workspace.Id == model.WorkspaceId))
            {
                errors[nameof(model.WorkspaceId)] = "Choose an available workspace.";
                return (false, false, errors);
            }

            var project = await _context.Projects.FirstOrDefaultAsync(item => item.Id == id);
            if (project is null) return (false, true, errors);
            project.Name = model.Name.Trim();
            project.Description = string.IsNullOrWhiteSpace(model.Description) ? null : model.Description.Trim();
            project.WorkspaceId = model.WorkspaceId;
            await _context.SaveChangesAsync();
            return (true, false, errors);
        }

        public Task<ProjectPermissionsViewModel?> GetPermissionsAsync(int id) => _context.Projects.AsNoTracking()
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

            var project = await _context.Projects.Include(item => item.PermissionSettings).FirstOrDefaultAsync(item => item.Id == id);
            if (project is null) return (false, true, errors);
            var settings = project.PermissionSettings ?? new ProjectPermissionSettings { ProjectId = id };
            settings.ViewAccess = model.ViewAccess;
            settings.EditAccess = model.EditAccess;
            settings.UpdatedAt = DateTime.UtcNow;
            if (project.PermissionSettings is null) _context.ProjectPermissionSettings.Add(settings);
            await _context.SaveChangesAsync();
            return (true, false, errors);
        }

        public async Task<bool> ArchiveAsync(int id, int? userId)
        {
            await using var transaction = await _context.Database.BeginTransactionAsync();
            var project = await _context.Projects.FirstOrDefaultAsync(item => item.Id == id);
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
            await using var transaction = await _context.Database.BeginTransactionAsync();
            var project = await _context.Projects.FirstOrDefaultAsync(item => item.Id == id);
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
            await using var transaction = await _context.Database.BeginTransactionAsync();
            var project = await _context.Projects.FirstOrDefaultAsync(item => item.Id == id);
            if (project is null) return false;

            // Clear no-action/restrict dependents first. All selected rows are owned by this project.
            var taskIds = _context.Tasks.Where(task => task.ProjectId == id).Select(task => task.Id);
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
            return true;
        }
    }
}
