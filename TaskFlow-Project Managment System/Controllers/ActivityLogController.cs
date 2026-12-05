using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Context;
using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Models.Enums;
using TaskFlow_Project_Managment_System.Models.ViewModels;

namespace TaskFlow_Project_Managment_System.Controllers
{
    public class ActivityLogController : Controller
    {
        private readonly WorkFlowContext _context;

        public ActivityLogController(WorkFlowContext context)
        {
            _context = context;
        }

        [HttpGet]
        public async Task<IActionResult> Index(
            [FromQuery] ActivityLogViewModel filters,
            [FromQuery] bool clearFilters = false)
        {
            const string actionCookie = "ActivityLog.Action";
            const string fromDateCookie = "ActivityLog.FromDate";
            const string toDateCookie = "ActivityLog.ToDate";

            if (clearFilters)
            {
                DeleteFilterCookie(actionCookie);
                DeleteFilterCookie(fromDateCookie);
                DeleteFilterCookie(toDateCookie);

                filters.Action = null;
                filters.FromDate = null;
                filters.ToDate = null;

                if (Request.Cookies.TryGetValue(
                        "SelectedWorkspaceId",
                        out var savedWorkspaceId) &&
                    int.TryParse(savedWorkspaceId, out var selectedWorkspaceId))
                {
                    filters.WorkspaceId = selectedWorkspaceId;
                }
                else
                {
                    filters.WorkspaceId = null;
                }
            }
            else
            {
                var filterSubmitted =
                    Request.Query.ContainsKey("Action") ||
                    Request.Query.ContainsKey("FromDate") ||
                    Request.Query.ContainsKey("ToDate");

                if (filterSubmitted)
                {
                    SaveFilterCookie(actionCookie, filters.Action);

                    SaveFilterCookie(
                        fromDateCookie,
                        filters.FromDate?.ToString("yyyy-MM-dd"));

                    SaveFilterCookie(
                        toDateCookie,
                        filters.ToDate?.ToString("yyyy-MM-dd"));

                    if (filters.WorkspaceId.HasValue)
                    {
                        Response.Cookies.Append(
                            "SelectedWorkspaceId",
                            filters.WorkspaceId.Value.ToString(),
                            GetFilterCookieOptions());
                    }
                    else
                    {
                        Response.Cookies.Delete(
                            "SelectedWorkspaceId",
                            new CookieOptions { Path = "/" });
                    }
                }
                else
                {
                    if (Request.Cookies.TryGetValue(
                            actionCookie,
                            out var savedAction))
                    {
                        filters.Action = savedAction;
                    }

                    if (Request.Cookies.TryGetValue(
                            fromDateCookie,
                            out var savedFromDate) &&
                        DateTime.TryParseExact(
                            savedFromDate,
                            "yyyy-MM-dd",
                            CultureInfo.InvariantCulture,
                            DateTimeStyles.None,
                            out var fromDate))
                    {
                        filters.FromDate = fromDate;
                    }

                    if (Request.Cookies.TryGetValue(
                            toDateCookie,
                            out var savedToDate) &&
                        DateTime.TryParseExact(
                            savedToDate,
                            "yyyy-MM-dd",
                            CultureInfo.InvariantCulture,
                            DateTimeStyles.None,
                            out var toDate))
                    {
                        filters.ToDate = toDate;
                    }

                    if (!filters.WorkspaceId.HasValue &&
                        Request.Cookies.TryGetValue(
                            "SelectedWorkspaceId",
                            out var savedWorkspaceId) &&
                        int.TryParse(
                            savedWorkspaceId,
                            out var selectedWorkspaceId))
                    {
                        filters.WorkspaceId = selectedWorkspaceId;
                    }
                }
            }

            filters.Workspaces = await _context.WorkSpaces
                .AsNoTracking()
                .Where(workspace => workspace.OwnerId == 1)
                .OrderBy(workspace => workspace.Name)
                .ToListAsync();

            filters.ActivityLogs = await BuildQuery(filters)
                .OrderByDescending(activity => activity.CreatedAt)
                .ToListAsync();

            return View(filters);
        }

        [HttpGet]
        public async Task<IActionResult> Export(
            [FromQuery] ActivityLogViewModel filters)
        {
            var activities = await BuildQuery(filters)
                .OrderByDescending(activity => activity.CreatedAt)
                .ToListAsync();

            var csv = new StringBuilder();
            csv.AppendLine("Date,Workspace,User,Action,Description");

            foreach (var activity in activities)
            {
                var workspaceName = activity.Workspace?.Name
                    ?? (activity.EntityType == ActivityEntityType.Workspace
                        ? "Workspace event"
                        : "No workspace");

                var userName =
                    activity.ActorName ??
                    activity.User?.FullName ??
                    (activity.ActorType == ActivityActorType.System
                        ? "System"
                        : "Unknown user");

                var actionName =
                    $"{activity.EntityType} {activity.ActionType}";

                csv.AppendLine(string.Join(",",
                    EscapeCsv(activity.CreatedAt
                        .ToLocalTime()
                        .ToString("yyyy-MM-dd HH:mm:ss")),
                    EscapeCsv(workspaceName),
                    EscapeCsv(userName),
                    EscapeCsv(actionName),
                    EscapeCsv(activity.Description)));
            }

            var content = Encoding.UTF8.GetPreamble()
                .Concat(Encoding.UTF8.GetBytes(csv.ToString()))
                .ToArray();

            return File(
                content,
                "text/csv",
                $"activity-log-{DateTime.UtcNow:yyyyMMdd-HHmmss}.csv");
        }

        private IQueryable<ActivityLog> BuildQuery(
            ActivityLogViewModel filters)
        {
            var query = _context.ActivityLogs
                .AsNoTracking()
                .Include(activity => activity.Workspace)
                .Include(activity => activity.User)
                .Where(activity =>
                    (activity.Workspace != null &&
                     activity.Workspace.OwnerId == 1) ||
                    (activity.WorkspaceId == null &&
                     (activity.UserId == 1 ||
                      (activity.ActorType == ActivityActorType.System &&
                       activity.EntityType == ActivityEntityType.Workspace))));

            if (filters.WorkspaceId.HasValue)
            {
                var workspaceId = filters.WorkspaceId.Value;

                query = query.Where(activity =>
                    activity.WorkspaceId == workspaceId ||
                    (activity.WorkspaceId == null &&
                     activity.EntityType == ActivityEntityType.Workspace &&
                     activity.EntityId == workspaceId));
            }

            if (!string.IsNullOrWhiteSpace(filters.Action))
            {
                var searchTerms = filters.Action
                    .Split(
                        ' ',
                        StringSplitOptions.RemoveEmptyEntries |
                        StringSplitOptions.TrimEntries)
                    .Select(NormalizeActivitySearchTerm)
                    .Distinct()
                    .ToList();

                foreach (var term in searchTerms)
                {
                    var matchingActions = Enum
                        .GetValues<ActivityActionType>()
                        .Where(action => action.ToString().Contains(
                            term,
                            StringComparison.OrdinalIgnoreCase))
                        .ToArray();

                    var matchingEntities = Enum
                        .GetValues<ActivityEntityType>()
                        .Where(entity => entity.ToString().Contains(
                            term,
                            StringComparison.OrdinalIgnoreCase))
                        .ToArray();

                    query = query.Where(activity =>
                        matchingActions.Contains(activity.ActionType) ||
                        matchingEntities.Contains(activity.EntityType) ||
                        activity.Description.Contains(term) ||
                        (activity.ActorName != null &&
                         activity.ActorName.Contains(term)));
                }
            }

            if (filters.FromDate.HasValue)
            {
                query = query.Where(activity =>
                    activity.CreatedAt >= filters.FromDate.Value.Date);
            }

            if (filters.ToDate.HasValue)
            {
                var dayAfterToDate = filters.ToDate.Value.Date.AddDays(1);

                query = query.Where(activity =>
                    activity.CreatedAt < dayAfterToDate);
            }

            return query;
        }

        private static string NormalizeActivitySearchTerm(string term)
        {
            return term.Trim().ToLowerInvariant() switch
            {
                "create" or "creates" or "created" or "creating" or "creation"
                    => "creat",

                "edit" or "edited" or "editing" or
                "update" or "updated" or "updating"
                    => "updat",

                "delete" or "deleted" or "deleting"
                    => "delet",

                "invite" or "invited" or "inviting" or
                "invitation" or "invitations"
                    => "invit",

                _ => term.Trim()
            };
        }

        private void SaveFilterCookie(string key, string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                DeleteFilterCookie(key);
                return;
            }

            Response.Cookies.Append(
                key,
                value,
                GetFilterCookieOptions());
        }

        private void DeleteFilterCookie(string key)
        {
            Response.Cookies.Delete(
                key,
                new CookieOptions { Path = "/" });
        }

        private CookieOptions GetFilterCookieOptions()
        {
            return new CookieOptions
            {
                Expires = DateTimeOffset.UtcNow.AddDays(30),
                HttpOnly = true,
                IsEssential = true,
                SameSite = SameSiteMode.Lax,
                Secure = Request.IsHttps,
                Path = "/"
            };
        }

        private static string EscapeCsv(string? value)
        {
            var escapedValue = (value ?? string.Empty)
                .Replace("\"", "\"\"");

            return $"\"{escapedValue}\"";
        }
    }
}