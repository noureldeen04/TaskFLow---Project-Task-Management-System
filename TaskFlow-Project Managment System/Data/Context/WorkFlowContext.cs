using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Models.Entities;

namespace TaskFlow_Project_Managment_System.Data.Context
{
    public class WorkFlowContext : IdentityDbContext<User, IdentityRole<int>, int>
    {
        public WorkFlowContext(DbContextOptions<WorkFlowContext> options)
            : base(options)
        {
        }

        #region DbSets
        public override DbSet<User> Users { get; set; } = null!;
        public DbSet<WorkSpace> WorkSpaces { get; set; }
        public DbSet<Team> Teams { get; set; }
        public DbSet<TeamMember> TeamMembers { get; set; }
        public DbSet<ActivityLog> ActivityLogs { get; set; }
        public DbSet<Attachment> Attachments { get; set; }
        public DbSet<CommentReply> CommentReplies { get; set; }
        public DbSet<Project> Projects { get; set; }
        public DbSet<AllTask> Tasks { get; set; }
        public DbSet<ProjectPermissionSettings> ProjectPermissionSettings { get; set; }
        public DbSet<Board> Boards { get; set; }
        public DbSet<BoardColumn> BoardColumns { get; set; }
        public DbSet<TaskAssignee> TaskAssignees { get; set; }
        public DbSet<SubTask> SubTasks { get; set; }
        public DbSet<TimeEntry> TimeEntries { get; set; }
        public DbSet<Label> Labels { get; set; }
        public DbSet<TaskLabel> TaskLabels { get; set; }
        public DbSet<CustomField> CustomFields { get; set; }
        public DbSet<TaskCustomFieldValue> TaskCustomFieldValues { get; set; }
        public DbSet<Comments> Comments { get; set; }
        public DbSet<Notification> Notifications { get; set; }
        public DbSet<WorkspaceInvitation> WorkspaceInvitations { get; set; }
        public DbSet<SystemSettings> SystemSettings { get; set; }
        public DbSet<WorkspaceSubscription> WorkspaceSubscriptions { get; set; }
        public DbSet<BillingRecord> BillingRecords { get; set; }
        #endregion

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            // Identity's own mappings must run first; the configurations below build on them.
            base.OnModelCreating(modelBuilder);

            // Apply all configurations from the assembly containing the WorkFlowContext class
            modelBuilder.ApplyConfigurationsFromAssembly(typeof(WorkFlowContext).Assembly);
        }
    }
}