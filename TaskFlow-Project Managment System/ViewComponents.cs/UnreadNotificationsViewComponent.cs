
using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Models.ViewModels;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow_Project_Managment_System.ViewComponents
{
    public class UnreadNotificationsViewComponent : ViewComponent
    {
        private readonly WorkFlowContext _context;
        private readonly UserManager<User> _userManager;
        private readonly WorkspaceAccessService _workspaceAccess;

        public UnreadNotificationsViewComponent(
            WorkFlowContext context,
            UserManager<User> userManager,
            WorkspaceAccessService workspaceAccess)
        {
            _context = context;
            _userManager = userManager;
            _workspaceAccess = workspaceAccess;
        }

        public async Task<IViewComponentResult> InvokeAsync()
        {
            if (User is not ClaimsPrincipal principal ||
                principal.Identity?.IsAuthenticated != true)
            {
                return View(new NotificationDropdownViewModel());
            }

            var currentUser = await _userManager.GetUserAsync(principal);

            if (currentUser is null)
            {
                return View(new NotificationDropdownViewModel());
            }

            var selectedWorkspaceId =
                await _workspaceAccess.GetSelectedWorkspaceIdAsync();

            var notificationsQuery = _context.Notifications
                .AsNoTracking()
                .Where(notification =>
                    notification.UserId == currentUser.Id &&
                    notification.WorkspaceId == selectedWorkspaceId);

            var model = new NotificationDropdownViewModel
            {
                UnreadCount = await notificationsQuery.CountAsync(
                    notification => !notification.IsRead),

                RecentNotifications = await notificationsQuery
                    .OrderByDescending(notification => notification.CreatedAt)
                    .Take(5)
                    .ToListAsync()
            };

            return View(model);
        }
    }
}
