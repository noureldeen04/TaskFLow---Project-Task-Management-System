using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Context;
using TaskFlow_Project_Managment_System.Models;

namespace TaskFlow_Project_Managment_System.ViewComponents
{
    public class UnreadNotificationsViewComponent : ViewComponent
    {
        private readonly WorkFlowContext _context;
        private readonly UserManager<User> _userManager;

        public UnreadNotificationsViewComponent(WorkFlowContext context, UserManager<User> userManager)
        {
            _context = context;
            _userManager = userManager;
        }

        public async Task<IViewComponentResult> InvokeAsync()
        {
            if (User is not ClaimsPrincipal principal ||
                principal.Identity?.IsAuthenticated != true)
            {
                return View(0);
            }

            var currentUser = await _userManager.GetUserAsync(principal);

            if (currentUser is null)
            {
                return View(0);
            }

            var unreadCount = await _context.Notifications
                .AsNoTracking()
                .CountAsync(notification =>
                    notification.UserId == currentUser.Id &&
                    !notification.IsRead);

            return View(unreadCount);
        }
    }
}
