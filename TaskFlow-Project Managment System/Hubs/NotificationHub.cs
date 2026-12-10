
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace TaskFlow_Project_Managment_System.Hubs
{
    [Authorize]
    public class NotificationHub : Hub
    {
    }
}
