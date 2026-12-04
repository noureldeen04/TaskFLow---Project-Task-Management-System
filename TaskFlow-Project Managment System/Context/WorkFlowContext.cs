using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Models.Enums;

namespace TaskFlow_Project_Managment_System.Context
{
    public class WorkFlowContext : DbContext
    {
        public WorkFlowContext(DbContextOptions<WorkFlowContext> options)
            : base(options)
        {
        }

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
        public DbSet<Notification> Notifications { get; set; }


        public DbSet<Team> Teams { get; set; }
        public DbSet<TeamMember> TeamMembers { get; set; }



        public DbSet<ActivityLog> ActivityLogs { get; set; }

        public DbSet<Attachment> Attachments { get; set; }

        public DbSet<CommentReply> CommentReplies { get; set; }


        // Nour-Zoubaa Connection string
        // "Data Source=ZOUBAA\\SQLEXPRESS;Initial Catalog=TaskFlowFP;Integrated Security=True;Connect Timeout=30;Encrypt=True;Trust Server Certificate=True;Application Intent=ReadWrite;Multi Subnet Failover=False;Command Timeout=30"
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
                e.HasKey(user => user.Id);
                e.HasIndex(user => user.Email).IsUnique();

                e.Property(user => user.FullName)
                    .IsRequired()
                    .HasMaxLength(100);

                e.Property(user => user.Email)
                    .IsRequired()
                    .HasMaxLength(250);

                e.HasOne(user => user.workSpaces)
                    .WithMany(workspace => workspace.Members)
                    .HasForeignKey(user => user.WorkspaceId)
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
                e.HasKey(workspace => workspace.Id);

                e.Property(workspace => workspace.Name)
                    .IsRequired()
                    .HasMaxLength(100);

                e.Property(workspace => workspace.Description)
                    .HasMaxLength(500);

                e.HasOne(workspace => workspace.Owner)
                    .WithMany(user => user.OwnedWorkspaces)
                    .HasForeignKey(workspace => workspace.OwnerId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<Team>(e =>
            {
                e.ToTable("Teams");
                e.HasKey(team => team.Id);

                e.Property(team => team.Name)
                    .IsRequired()
                    .HasMaxLength(100);

                e.Property(team => team.Description)
                    .HasMaxLength(500);

                e.HasOne(team => team.WorkSpace)
                    .WithMany(workspace => workspace.Teams)
                    .HasForeignKey(team => team.WorkspaceId)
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
                 .IsRequired(false)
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
                e.HasKey(project => project.Id);

                e.Property(project => project.Name)
                    .IsRequired()
                    .HasMaxLength(100);

                e.Property(project => project.Description)
                    .HasMaxLength(1000);

                e.HasOne(project => project.workSpaces)
                    .WithMany(workspace => workspace.Projects)
                    .HasForeignKey(project => project.WorkspaceId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Cascade);

                e.HasOne(project => project.Users)
                    .WithMany(user => user.CreatedProjects)
                    .HasForeignKey(project => project.CreatedByUserId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Restrict);

                e.HasOne(project => project.PermissionSettings)
                    .WithOne(settings => settings.Project)
                    .HasForeignKey<ProjectPermissionSettings>(
                        settings => settings.ProjectId)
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
                e.HasKey(task => task.Id);

                e.Property(task => task.Title)
                    .IsRequired()
                    .HasMaxLength(200);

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
                e.HasKey(board => board.Id);

                e.Property(board => board.Title)
                    .IsRequired()
                    .HasMaxLength(150);

                e.Property(board => board.Description)
                    .HasMaxLength(500);

                e.HasOne(board => board.Project)
                    .WithMany(project => project.Boards)
                    .HasForeignKey(board => board.ProjectId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<BoardColumn>(e =>
            {
                e.ToTable("BoardColumns");
                e.HasKey(column => column.Id);

                e.Property(column => column.Title)
                    .IsRequired()
                    .HasMaxLength(100);

                e.Property(column => column.Status)
                    .HasConversion<int>()
                    .IsRequired();

                e.HasOne(column => column.Board)
                    .WithMany(board => board.Columns)
                    .HasForeignKey(column => column.BoardId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Cascade);

                e.HasIndex(column => new { column.BoardId, column.Order })
                    .IsUnique();
            });

            modelBuilder.Entity<TaskAssignee>(e =>
            {
                e.ToTable("TaskAssignees");
                e.HasKey(assignment => new { assignment.TaskId, assignment.UserId });

                e.Property(assignment => assignment.AssignedAt)
                    .IsRequired();

                e.HasOne(assignment => assignment.Task)
                    .WithMany(task => task.TaskAssignees)
                    .HasForeignKey(assignment => assignment.TaskId)
                    .OnDelete(DeleteBehavior.Cascade);

                e.HasOne(assignment => assignment.User)
                    .WithMany(user => user.TaskAssignments)
                    .HasForeignKey(assignment => assignment.UserId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<SubTask>(e =>
            {
                e.ToTable("Subtasks");
                e.HasKey(subTask => subTask.Id);

                e.Property(subTask => subTask.Title)
                    .IsRequired()
                    .HasMaxLength(200);

                e.Property(subTask => subTask.IsCompleted)
                    .IsRequired();

                e.HasOne(subTask => subTask.Task)
                    .WithMany(task => task.subtasks)
                    .HasForeignKey(subTask => subTask.TaskId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Cascade);

                e.HasIndex(subTask => new { subTask.TaskId, subTask.Position });
            });

            modelBuilder.Entity<Label>(e =>
            {
                e.ToTable("Labels");
                e.HasKey(label => label.Id);

                e.Property(label => label.Name)
                    .IsRequired()
                    .HasMaxLength(50);

                e.Property(label => label.Color)
                    .IsRequired()
                    .HasMaxLength(7);

                // Project 1:M Label
                e.HasOne(l => l.Project)
                    .WithMany(p => p.Labels)
                    .HasForeignKey(l => l.ProjectId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Cascade);

                e.HasIndex(label => new { label.ProjectId, label.Name })
                    .IsUnique();
            });




            modelBuilder.Entity<TaskLabel>(e =>
            {
                e.ToTable("TaskLabels");
                e.HasKey(taskLabel => new { taskLabel.TaskId, taskLabel.LabelId });

                e.HasOne(taskLabel => taskLabel.tasks)
                    .WithMany(task => task.TaskLabels)
                    .HasForeignKey(taskLabel => taskLabel.TaskId)
                    .OnDelete(DeleteBehavior.NoAction);

                e.HasOne(taskLabel => taskLabel.labels)
                    .WithMany(label => label.TaskLabels)
                    .HasForeignKey(taskLabel => taskLabel.LabelId)
                    .OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<CustomField>(e =>
            {
                e.ToTable("CustomFields");
                e.HasKey(field => field.Id);

                e.Property(field => field.Name)
                    .IsRequired()
                    .HasMaxLength(100);

                e.Property(field => field.DataType)
                    .HasConversion<int>()
                    .IsRequired();

                e.Property(field => field.IsRequired)
                    .IsRequired();

                e.HasOne(field => field.Project)
                    .WithMany(project => project.CustomFields)
                    .HasForeignKey(field => field.ProjectId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Cascade);

                e.HasIndex(field => new { field.ProjectId, field.Name })
                    .IsUnique();
            });

            modelBuilder.Entity<TaskCustomFieldValue>(e =>
            {
                e.ToTable("TaskCustomFieldValues");
                e.HasKey(value => value.Id);

                e.Property(value => value.Value)
                    .HasMaxLength(4000);

                e.HasOne(value => value.Task)
                    .WithMany(task => task.customFieldValues)
                    .HasForeignKey(value => value.TaskId)
                    .OnDelete(DeleteBehavior.Cascade);

                e.HasOne(value => value.CustomField)
                    .WithMany(field => field.TaskCustomFieldValues)
                    .HasForeignKey(value => value.CustomFieldId)
                    .OnDelete(DeleteBehavior.Restrict);

                e.HasIndex(value => new { value.TaskId, value.CustomFieldId })
                    .IsUnique();
            });

            modelBuilder.Entity<Comments>(e =>
            {
                e.ToTable("Comments");
                e.HasKey(comment => comment.Id);

                e.Property(comment => comment.Content)
                    .IsRequired()
                    .HasMaxLength(4000);

                e.Property(comment => comment.CreatedAt)
                    .IsRequired();

                e.HasOne(comment => comment.Task)
                    .WithMany(task => task.comments)
                    .HasForeignKey(comment => comment.TaskId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Cascade);

                e.HasIndex(comment => comment.TaskId);

                e.HasOne(comment => comment.User)
                    .WithMany(user => user.comments)
                    .HasForeignKey(comment => comment.UserId)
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

            modelBuilder.Entity<Notification>(e =>
            {
                e.ToTable("Notifications");
                e.HasKey(notification => notification.Id);

                e.Property(notification => notification.Title)
                    .IsRequired()
                    .HasMaxLength(150);

                e.Property(notification => notification.Message)
                    .IsRequired()
                    .HasMaxLength(1000);

                e.Property(notification => notification.Type)
                    .IsRequired()
                    .HasMaxLength(50);

                e.Property(notification => notification.RelatedUrl)
                    .HasMaxLength(500);

                e.Property(notification => notification.IsRead)
                    .IsRequired();

                e.Property(notification => notification.CreatedAt)
                    .IsRequired();

                e.HasOne(notification => notification.User)
                    .WithMany()
                    .HasForeignKey(notification => notification.UserId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Cascade);

                e.HasOne(notification => notification.WorkSpace)
                    .WithMany()
                    .HasForeignKey(notification => notification.WorkspaceId)
                    .IsRequired(false)
                    .OnDelete(DeleteBehavior.SetNull);
            });
        }
    }
}