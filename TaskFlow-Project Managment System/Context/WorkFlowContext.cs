using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Models.Enums;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;

namespace TaskFlow_Project_Managment_System.Context
{
    public class WorkFlowContext : IdentityDbContext<User, IdentityRole<int>, int>
    {
        public WorkFlowContext(DbContextOptions<WorkFlowContext> options) : base(options) { }

        public override DbSet<User> Users { get; set; } = null!;

        public DbSet<WorkSpace> WorkSpaces { get; set; }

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


        public DbSet<Team> Teams { get; set; }
        public DbSet<TeamMember> TeamMembers { get; set; }



        public DbSet<ActivityLog> ActivityLogs { get; set; }

        public DbSet<Attachment> Attachments { get; set; }

        public DbSet<CommentReply> CommentReplies { get; set; }


        // Nour-Zoubaa Connection string
        // "Data Source=ZOUBAA\\SQLEXPRESS;Initial Catalog=TaskFlowFP;Integrated Security=True;Connect Timeout=30;Encrypt=True;Trust Server Certificate=True;Application Intent=ReadWrite;Multi Subnet Failover=False;Command Timeout=30"
        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        {
            optionsBuilder.UseSqlServer("Data Source=ZOUBAA\\SQLEXPRESS;Initial Catalog=TaskFlowFP;Integrated Security=True;Connect Timeout=30;Encrypt=True;Trust Server Certificate=True;Application Intent=ReadWrite;Multi Subnet Failover=False;Command Timeout=30");
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<IdentityUserLogin<int>>(entity =>
            {
                entity.Property(login => login.LoginProvider).HasMaxLength(128);
                entity.Property(login => login.ProviderKey).HasMaxLength(128);
            });

            modelBuilder.Entity<IdentityUserToken<int>>(entity =>
            {
                entity.Property(token => token.LoginProvider).HasMaxLength(128);
                entity.Property(token => token.Name).HasMaxLength(128);
            });


            modelBuilder.Entity<User>(e =>
            {
                e.ToTable("AspNetUsers");
                e.HasKey(u => u.Id);
                e.HasIndex(u => u.Email).IsUnique();
                e.Property(u => u.FullName).IsRequired().HasMaxLength(100);
                e.Property(u => u.Email).IsRequired().HasMaxLength(250);
                e.Property(u => u.PasswordHash).HasMaxLength(512).IsRequired(false);

                e.HasOne(u => u.workSpaces)
                    .WithMany(w => w.Members)
                    .HasForeignKey(u => u.WorkspaceId)
                    .IsRequired(false)
                    .OnDelete(DeleteBehavior.Restrict);
                //For AUTH
                e.Property(u => u.WorkspaceRole)
                .HasConversion<int>()
                .IsRequired()
                .HasDefaultValue(WorkspaceRole.Member);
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

                // Workspace Owner
                e.HasOne(w => w.Owner)
                    .WithMany(u => u.OwnedWorkspaces)
                    .HasForeignKey(w => w.OwnerId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<Project>(e =>
            {
                e.ToTable("Projects");
                e.HasKey(p => p.Id);
                e.Property(p => p.Name).IsRequired().HasMaxLength(100);
                e.Property(p => p.Description).HasMaxLength(1000);

                //workspace FK
                e.HasOne(p => p.workSpaces)
                .WithMany(p => p.Projects)
                .HasForeignKey(p => p.WorkspaceId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);

                //Created by user FK
                e.HasOne(p => p.Users)
                .WithMany(p => p.CreatedProjects)
                .HasForeignKey(p => p.CreatedByUserId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);

                e.HasOne(p => p.PermissionSettings)
                    .WithOne(settings => settings.Project)
                    .HasForeignKey<ProjectPermissionSettings>(settings => settings.ProjectId)
                    .OnDelete(DeleteBehavior.Cascade);



                e.Property(p => p.IsArchived)
                .IsRequired()
                .HasDefaultValue(false);

                e.Property(p => p.ArchivedAt)
                    .IsRequired(false);

                // Optional relationship with the user who archived the project
                e.HasOne<User>()
                    .WithMany()
                    .HasForeignKey(p => p.ArchivedByUserId)
                    .IsRequired(false)
                    .OnDelete(DeleteBehavior.Restrict);

                    e.HasIndex(p => p.IsArchived);

                    e.HasIndex(p => p.ArchivedByUserId);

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


                //relation with project 
                e.HasOne(t => t.projects)
                .WithMany(t => t.ProjectTasks)
                .HasForeignKey(t => t.ProjectId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);
                e.HasIndex(t => t.ProjectId);
                //position for task in column
                e.Property(t => t.Position)
                .IsRequired()
                .HasDefaultValue(0);

                e.HasIndex(t => new { t.BoardColumnId, t.Position });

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

                e.Property(t => t.IsArchived)
                    .IsRequired()
                    .HasDefaultValue(false);

                e.Property(t => t.ArchivedAt)
                    .IsRequired(false);

                // Optional relationship with the user who archived the task
                e.HasOne<User>()
                    .WithMany()
                    .HasForeignKey(t => t.ArchivedByUserId)
                    .IsRequired(false)
                    .OnDelete(DeleteBehavior.Restrict);

                e.HasIndex(t => t.IsArchived);

                e.HasIndex(t => t.ArchivedByUserId);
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

            modelBuilder.Entity<Team>(e =>
            {
                e.ToTable("Teams");

                e.HasKey(t => t.Id);

                e.Property(t => t.Name)
                    .IsRequired()
                    .HasMaxLength(100);

                e.Property(t => t.Description)
                    .HasMaxLength(500);

                e.Property(t => t.CreatedAt)
                    .IsRequired();

                // Workspace 1:M Teams
                e.HasOne(t => t.Workspace)
                    .WithMany(w => w.Teams)
                    .HasForeignKey(t => t.WorkspaceId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Cascade);

                // Prevent duplicate team names inside the same workspace
                e.HasIndex(t => new { t.WorkspaceId, t.Name })
                    .IsUnique();
            });
            modelBuilder.Entity<TeamMember>(e =>
            {
                e.ToTable("TeamMembers");

                // Composite Primary Key
                e.HasKey(tm => new { tm.TeamId, tm.UserId });

                e.Property(tm => tm.JoinedAt)
                    .IsRequired();

                // Team 1:M TeamMembers
                e.HasOne(tm => tm.Team)
                    .WithMany(t => t.TeamMembers)
                    .HasForeignKey(tm => tm.TeamId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Cascade);

                // User 1:M TeamMembers
                e.HasOne(tm => tm.User)
                    .WithMany(u => u.TeamMemberships)
                    .HasForeignKey(tm => tm.UserId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<ActivityLog>(e =>
            {
                e.ToTable("ActivityLogs");

                e.HasKey(a => a.Id);

                e.Property(a => a.ActorType)
                    .HasConversion<int>()
                    .IsRequired();

                e.Property(a => a.EntityType)
                    .HasConversion<int>()
                    .IsRequired();

                e.Property(a => a.ActionType)
                    .HasConversion<int>()
                    .IsRequired();

                e.Property(a => a.ActorName)
                    .HasMaxLength(100);

                e.Property(a => a.Description)
                    .IsRequired()
                    .HasMaxLength(1000);

                e.Property(a => a.OldValues);

                e.Property(a => a.NewValues);

                e.Property(a => a.CreatedAt)
                    .IsRequired();

                // Workspace 1:M ActivityLogs (optional)
                e.HasOne(a => a.Workspace)
                    .WithMany(w => w.ActivityLogs)
                    .HasForeignKey(a => a.WorkspaceId)
                    .IsRequired(false)
                    .OnDelete(DeleteBehavior.SetNull);

                // User 1:M ActivityLogs (optional actor)
                e.HasOne(a => a.User)
                    .WithMany(u => u.ActivityLogs)
                    .HasForeignKey(a => a.UserId)
                    .IsRequired(false)
                    .OnDelete(DeleteBehavior.SetNull);

                // Activity history indexes
                e.HasIndex(a => new { a.WorkspaceId, a.CreatedAt });

                e.HasIndex(a => new { a.UserId, a.CreatedAt });

                e.HasIndex(a => new { a.EntityType, a.EntityId });

                e.HasIndex(a => new { a.ActionType, a.CreatedAt });
            });


            modelBuilder.Entity<Attachment>(e =>
            {

                e.ToTable("Attachments");

                e.HasKey(a => a.Id);

                e.Property(a => a.FileName)
                    .IsRequired()
                    .HasMaxLength(255);

                e.Property(a => a.StoredFileName)
                    .IsRequired()
                    .HasMaxLength(255);

                e.Property(a => a.StorageKey)
                    .IsRequired()
                    .HasMaxLength(1000);

                e.Property(a => a.ContentType)
                    .IsRequired()
                    .HasMaxLength(150);

                e.Property(a => a.FileSize)
                    .IsRequired();

                e.Property(a => a.UploadedAt)
                    .IsRequired();

                // Task 1:M Attachments
                e.HasOne(a => a.Task)
                    .WithMany(t => t.Attachments)
                    .HasForeignKey(a => a.TaskId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Cascade);

                // User 1:M UploadedAttachments
                e.HasOne(a => a.UploadedByUser)
                    .WithMany(u => u.UploadedAttachments)
                    .HasForeignKey(a => a.UploadedByUserId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Restrict);

                e.HasIndex(a => a.TaskId);

                e.HasIndex(a => a.UploadedByUserId);

                e.HasIndex(a => a.StoredFileName)
                    .IsUnique();
            });

            modelBuilder.Entity<CommentReply>(e =>
            {
                e.ToTable("CommentReplies");

                e.HasKey(r => r.Id);

                e.Property(r => r.Content)
                    .IsRequired()
                    .HasMaxLength(4000);

                e.Property(r => r.CreatedAt)
                    .IsRequired();

                // Comment 1:M Replies
                e.HasOne(r => r.Comment)
                    .WithMany(c => c.Replies)
                    .HasForeignKey(r => r.CommentId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Cascade);

                // User 1:M CommentReplies
                e.HasOne(r => r.User)
                    .WithMany(u => u.CommentReplies)
                    .HasForeignKey(r => r.UserId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Restrict);

                e.HasIndex(r => r.CommentId);

                e.HasIndex(r => r.UserId);
            });


        }

    }
}
