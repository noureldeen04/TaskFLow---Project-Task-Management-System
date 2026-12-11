using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow_Project_Managment_System.Hubs
{
    [Authorize]
    public class NotificationHub(BoardPresenceTracker presence, WorkFlowContext db) : Hub
    {
        public async Task JoinBoard(string boardId)
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, BoardGroup(boardId));
            var name = GetCurrentUserName();
            var users = presence.Join(boardId, Context.ConnectionId, name);
            await Clients.Group(BoardGroup(boardId)).SendAsync("BoardPresenceChanged", new { boardId, users });
        }

        public async Task LeaveBoard(string boardId)
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, BoardGroup(boardId));
            var users = presence.Leave(boardId, Context.ConnectionId);
            await Clients.Group(BoardGroup(boardId)).SendAsync("BoardPresenceChanged", new { boardId, users });
        }

        public override async Task OnDisconnectedAsync(Exception? exception)
        {
            foreach (var update in presence.LeaveAll(Context.ConnectionId))
                await Clients.Group(BoardGroup(update.BoardId)).SendAsync("BoardPresenceChanged", new { boardId = update.BoardId, users = update.Users });
            await base.OnDisconnectedAsync(exception);
        }

        private string GetCurrentUserName()
        {
            var email = Context.User?.Identity?.Name;
            if (string.IsNullOrWhiteSpace(email)) return "User";
            var user = db.Users.AsNoTracking().FirstOrDefault(u => u.Email == email);
            return string.IsNullOrWhiteSpace(user?.FullName) ? email : user.FullName;
        }

        public static string BoardGroup(string boardId) => $"board-{boardId}";
        public static string BoardGroup(int boardId) => $"board-{boardId}";
    }
}