using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Context;

namespace TaskFlow_Project_Managment_System.ViewComponents
{
    public class UnreadNotificationsViewComponent : ViewComponent
    {
        private readonly WorkFlowContext _context;

        public UnreadNotificationsViewComponent(WorkFlowContext context)
        {
            _context = context;
        }

        public async Task<IViewComponentResult> InvokeAsync()
        {
            var unreadCount = await _context.Notifications
                .CountAsync(notification =>
                    notification.UserId == 1 &&
                    !notification.IsRead);

            return View(unreadCount);
        }
    }
}