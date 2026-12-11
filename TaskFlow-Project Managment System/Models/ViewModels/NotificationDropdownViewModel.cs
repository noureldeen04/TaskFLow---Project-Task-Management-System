
using TaskFlow_Project_Managment_System.Models.Entities;

namespace TaskFlow_Project_Managment_System.Models.ViewModels
{
    public class NotificationDropdownViewModel
    {
        public List<Notification> RecentNotifications { get; set; } = new();

        public int UnreadCount { get; set; }
    }
}
