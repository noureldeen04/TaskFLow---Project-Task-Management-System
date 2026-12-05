using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Models.Entities;

namespace TaskFlow_Project_Managment_System.Models.ViewModels
{
    public class ActivityLogViewModel
    {
        public List<ActivityLog> ActivityLogs { get; set; } = new();
        public List<WorkSpace> Workspaces { get; set; } = new();

        public int? WorkspaceId { get; set; }
        public string? Action { get; set; }
        public DateTime? FromDate { get; set; }
        public DateTime? ToDate { get; set; }
    }
}