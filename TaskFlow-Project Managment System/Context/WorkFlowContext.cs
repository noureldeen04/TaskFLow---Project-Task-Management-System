using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Models.Entities;

namespace TaskFlow_Project_Managment_System.Context
{
    public class WorkFlowContext : DbContext
    {
        

        public DbSet<User> Users { get; set; } 

        public DbSet<WorkSpace> WorkSpaces { get; set; }
        public DbSet<Team> Teams { get; set; }
        public DbSet<ActivityLog> ActivityLogs { get; set; }
        public DbSet<WorkspaceInvitation> WorkspaceInvitations { get; set; }
        public DbSet<Project> Projects { get; set; }
        public DbSet<AllTask> Tasks { get; set; }
        public DbSet<ProjectPermissionSettings> ProjectPermissionSettings { get; set; }

        public DbSet<Board> Boards { get; set; }

        public DbSet<BoardColumn> BoardColumns { get; set; }

        public DbSet<TaskAssignee> TaskAssignees { get; set; }

        public DbSet<SubTask> SubTasks { get; set; }

        public DbSet<Label> Labels { get; set; }

        public DbSet<TaskLabel> TaskLabels { get; set; }

        public DbSet<CustomField> CustomFields { get; set; }

        public DbSet<TaskCustomFieldValue> TaskCustomFieldValues { get; set; }

        public DbSet<Comments> Comments { get; set; }

        // Nour-Zoubaa Connection string
        // "Data Source=ZOUBAA\\SQLEXPRESS;Initial Catalog=TaskFlowFP;Integrated Security=True;Connect Timeout=30;Encrypt=True;Trust Server Certificate=True;Application Intent=ReadWrite;Multi Subnet Failover=False;Command Timeout=30"
        public WorkFlowContext(DbContextOptions<WorkFlowContext> options)
            : base(options)
        {
        }
        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        {
            if (!optionsBuilder.IsConfigured)
            {
                optionsBuilder.UseSqlServer(
                    "Server=.;Database=TaskFlow_Local;Trusted_Connection=True;TrustServerCertificate=True;");
            }
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<User>(e =>
            {
                e.ToTable("users");
                e.HasKey(u => u.Id);
                e.HasIndex(u => u.Email).IsUnique();
                e.Property(u => u.FullName).IsRequired().HasMaxLength(100);
                e.Property(u => u.Email).IsRequired().HasMaxLength(250);

                e.HasOne(u => u.workSpaces)
                    .WithMany(w => w.Members)
                    .HasForeignKey(u => u.WorkspaceId)
                    .IsRequired(false)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<WorkSpace>(e =>
            {
                e.ToTable("Workspaces");
                e.HasKey(w => w.Id);

                e.Property(w => w.Name)
                    .IsRequired()
                    .HasMaxLength(100);

                e.Property(w => w.Description)
                    .HasMaxLength(500);

                e.HasOne(w => w.Owner)
                    .WithMany(u => u.OwnedWorkspaces)
                    .HasForeignKey(w => w.OwnerId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<Team>(e =>
            {
                e.ToTable("Teams");
                e.HasKey(t => t.Id);

                e.Property(t => t.Name)
                    .IsRequired()
                    .HasMaxLength(100);

                e.Property(t => t.Description)
                    .HasMaxLength(500);

                e.HasOne(t => t.WorkSpace)
                    .WithMany(w => w.Teams)
                    .HasForeignKey(t => t.WorkspaceId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<ActivityLog>(e =>
            {
                e.ToTable("ActivityLogs");
                e.HasKey(activity => activity.Id);

                e.Property(activity => activity.Action)
                    .IsRequired()
                    .HasMaxLength(100);

                e.Property(activity => activity.Description)
                    .HasMaxLength(500);

                e.HasOne(activity => activity.WorkSpace)
                    .WithMany(workspace => workspace.ActivityLogs)
                    .HasForeignKey(activity => activity.WorkspaceId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Cascade);

                e.HasOne(activity => activity.User)
                    .WithMany()
                    .HasForeignKey(activity => activity.UserId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<WorkspaceInvitation>(e =>
            {
                e.ToTable("WorkspaceInvitations");
                e.HasKey(invitation => invitation.Id);

                e.Property(invitation => invitation.Email)
                    .IsRequired()
                    .HasMaxLength(250);

                e.Property(invitation => invitation.Status)
                    .IsRequired()
                    .HasMaxLength(30);

                e.HasOne(invitation => invitation.WorkSpace)
                    .WithMany(workspace => workspace.Invitations)
                    .HasForeignKey(invitation => invitation.WorkspaceId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Cascade);

                e.HasOne(invitation => invitation.InvitedByUser)
                    .WithMany()
                    .HasForeignKey(invitation => invitation.InvitedByUserId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<Project>(e =>
            {
                e.ToTable("Projects");
                e.HasKey(p => p.Id);

                e.Property(p => p.Name)
                    .IsRequired()
                    .HasMaxLength(100);

                e.Property(p => p.Description)
                    .HasMaxLength(1000);

                e.HasOne(p => p.workSpaces)
                    .WithMany(workspace => workspace.Projects)
                    .HasForeignKey(p => p.WorkspaceId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Cascade);

                e.HasOne(p => p.Users)
                    .WithMany(user => user.CreatedProjects)
                    .HasForeignKey(p => p.CreatedByUserId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Restrict);

                e.HasOne(p => p.PermissionSettings)
                    .WithOne(settings => settings.Project)
                    .HasForeignKey<ProjectPermissionSettings>(
                        settings => settings.ProjectId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<ProjectPermissionSettings>(e =>
            {
                e.ToTable("ProjectPermissionSettings");
                e.HasKey(settings => settings.ProjectId);

                e.Property(settings => settings.ViewAccess).IsRequired();
                e.Property(settings => settings.EditAccess).IsRequired();
                e.Property(settings => settings.UpdatedAt).IsRequired();
            });

            modelBuilder.Entity<AllTask>(e =>
            {
                e.ToTable("Tasks");
                e.HasKey(t => t.Id);
                e.Property(t => t.Title).IsRequired().HasMaxLength(200);
                e.Property(t => t.Description).HasMaxLength(4000);
                e.Property(t => t.Priority).HasConversion<int>().IsRequired();
                e.Property(t => t.EstimatedTime).HasPrecision(8, 2);

                e.Property(t => t.Title)
                    .IsRequired()
                    .HasMaxLength(200);

                e.Property(t => t.Description)
                    .HasMaxLength(4000);

                e.HasOne(t => t.projects)
                .WithMany(t => t.ProjectTasks)
                .HasForeignKey(t => t.ProjectId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);
                e.HasIndex(t => t.ProjectId);



                //relations with user table 
                //Creation
                e.HasOne(t => t.CreatedByUser)
                .WithMany(t => t.CreatedTasks)
                .HasForeignKey(t => t.CreatedByUserId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);

                e.HasOne(t => t.BoardColumn)
                .WithMany(c => c.Tasks)
                .HasForeignKey(t => t.BoardColumnId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);
                e.HasIndex(t => t.BoardColumnId);
            });

            modelBuilder.Entity<Board>(e =>
            {
                e.ToTable("Boards");

                e.HasKey(b => b.Id);

                e.Property(b => b.Title)
                    .IsRequired()
                    .HasMaxLength(150);

                e.Property(b => b.Description)
                    .HasMaxLength(500);

                e.HasOne(b => b.Project)
                    .WithMany(p => p.Boards)
                    .HasForeignKey(b => b.ProjectId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<BoardColumn>(e =>
            {
                e.ToTable("BoardColumns");

                e.HasKey(c => c.Id);
                e.Property(c => c.Title).IsRequired().HasMaxLength(100);
                e.Property(c => c.Status).HasConversion<int>().IsRequired();


                e.HasOne(c => c.Board)
                    .WithMany(b => b.Columns)
                    .HasForeignKey(c => c.BoardId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Cascade);

                e.HasIndex(c => new { c.BoardId, c.Order }).IsUnique();
            });

            modelBuilder.Entity<TaskAssignee>(e =>
            {
                e.ToTable("TaskAssignees");

                // Composite Primary Key
                e.HasKey(ta => new { ta.TaskId, ta.UserId });

                e.Property(ta => ta.AssignedAt)
                    .IsRequired();

                // Task relationship
                e.HasOne(ta => ta.Task)
                    .WithMany(t => t.TaskAssignees)
                    .HasForeignKey(ta => ta.TaskId)
                    .OnDelete(DeleteBehavior.Cascade);

                // User relationship
                e.HasOne(ta => ta.User)
                    .WithMany(u => u.TaskAssignments)
                    .HasForeignKey(ta => ta.UserId)
                    .OnDelete(DeleteBehavior.Restrict);
            });


            modelBuilder.Entity<SubTask>(e =>
            {
                e.ToTable("Subtasks");

                e.HasKey(s => s.Id);

                e.Property(s => s.Title)
                    .IsRequired()
                    .HasMaxLength(200);

                e.Property(s => s.IsCompleted)
                    .IsRequired();

                e.HasOne(s => s.Task)
                    .WithMany(t => t.subtasks)
                    .HasForeignKey(s => s.TaskId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Cascade);

                e.HasIndex(s => new { s.TaskId, s.Position });
            });


            modelBuilder.Entity<Label>(e =>
            {
                e.ToTable("Labels");

                e.HasKey(l => l.Id);
                e.Property(l => l.Name)
                    .IsRequired()
                    .HasMaxLength(50);

                e.Property(l => l.Color)
                    .IsRequired()
                    .HasMaxLength(7);
                
                // Project 1:M Label
                e.HasOne(l => l.Project)
                    .WithMany(p => p.Labels)
                    .HasForeignKey(l => l.ProjectId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Cascade);

                // Avoid duplicate label names within the same project
                e.HasIndex(l => new { l.ProjectId, l.Name })
                    .IsUnique();
            });

            


            modelBuilder.Entity<TaskLabel>(e =>
            {
                e.ToTable("TaskLabels");

                // Composite Primary Key
                e.HasKey(tl => new { tl.TaskId, tl.LabelId });

                // Task relationship
                e.HasOne(tl => tl.tasks)
                    .WithMany(t => t.TaskLabels)
                    .HasForeignKey(tl => tl.TaskId)
                    .OnDelete(DeleteBehavior.NoAction);

                // Label relationship
                e.HasOne(tl => tl.labels)
                    .WithMany(l => l.TaskLabels)
                    .HasForeignKey(tl => tl.LabelId)
                    .OnDelete(DeleteBehavior.NoAction);
            });


            modelBuilder.Entity<CustomField>(e =>
            {
                e.ToTable("CustomFields");

                e.HasKey(cf => cf.Id);

                e.Property(cf => cf.Name)
                    .IsRequired()
                    .HasMaxLength(100);

                e.Property(cf => cf.DataType)
                    .HasConversion<int>()
                    .IsRequired();

                e.Property(cf => cf.IsRequired)
                    .IsRequired();

                // Project 1:M CustomField
                e.HasOne(cf => cf.Project)
                    .WithMany(p => p.CustomFields)
                    .HasForeignKey(cf => cf.ProjectId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Cascade);

                e.HasIndex(cf => new { cf.ProjectId, cf.Name })
                    .IsUnique();
            });

            modelBuilder.Entity<TaskCustomFieldValue>(e =>
            {
                e.ToTable("TaskCustomFieldValues");

                e.HasKey(v => v.Id);

                e.Property(v => v.Value)
                    .HasMaxLength(4000);

                // Task relationship
                e.HasOne(v => v.Task)
                    .WithMany(t => t.customFieldValues)
                    .HasForeignKey(v => v.TaskId)
                    .OnDelete(DeleteBehavior.Cascade);

                // CustomField relationship
                e.HasOne(v => v.CustomField)
                    .WithMany(cf => cf.TaskCustomFieldValues)
                    .HasForeignKey(v => v.CustomFieldId)
                    .OnDelete(DeleteBehavior.Restrict);

                // Each task has only one value per custom field
                e.HasIndex(v => new { v.TaskId, v.CustomFieldId })
                    .IsUnique();
            });
            modelBuilder.Entity<Comments>(e =>
            {
                e.ToTable("Comments");

                e.HasKey(c => c.Id);

                e.Property(c => c.Content)
                    .IsRequired()
                    .HasMaxLength(4000);

                e.Property(c => c.CreatedAt)
                    .IsRequired();

                // Task 1:M Comments
                e.HasOne(c => c.Task)
                    .WithMany(t => t.comments)
                    .HasForeignKey(c => c.TaskId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Cascade);
                e.HasIndex(c => c.TaskId);
                // User 1:M Comments
                e.HasOne(c => c.User)
                    .WithMany(u => u.comments)
                    .HasForeignKey(c => c.UserId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Restrict);
                e.HasIndex(c => c.UserId);

            });


        }
    }
}