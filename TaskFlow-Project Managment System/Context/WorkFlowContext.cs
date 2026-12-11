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
        public WorkFlowContext(DbContextOptions<WorkFlowContext> options)
            : base(options)
        {
        }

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
                e.Property(u => u.FullName).IsRequired().HasMaxLength(100);
                e.Property(u => u.Email).IsRequired().HasMaxLength(250);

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

                e.Property(user => user.WorkspaceRole)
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

                e.Property(project => project.IsArchived)
                    .IsRequired()
                    .HasDefaultValue(false);

                e.Property(project => project.ArchivedAt)
                    .IsRequired(false);

                e.HasOne<User>()
                    .WithMany()
                    .HasForeignKey(project => project.ArchivedByUserId)
                    .IsRequired(false)
                    .OnDelete(DeleteBehavior.Restrict);

                e.HasIndex(project => project.IsArchived);
                e.HasIndex(project => project.ArchivedByUserId);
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

                e.Property(task => task.Description)
                    .HasMaxLength(4000);

                e.Property(task => task.Priority)
                    .HasConversion<int>()
                    .IsRequired();

                e.Property(task => task.EstimatedTime)
                    .HasPrecision(8, 2);

                e.HasOne(task => task.projects)
                    .WithMany(project => project.ProjectTasks)
                    .HasForeignKey(task => task.ProjectId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Cascade);

                e.HasIndex(task => task.ProjectId);

                e.Property(task => task.Position)
                    .IsRequired()
                    .HasDefaultValue(0);

                e.HasIndex(task => new
                {
                    task.BoardColumnId,
                    task.Position
                });

                e.HasOne(task => task.CreatedByUser)
                    .WithMany(user => user.CreatedTasks)
                    .HasForeignKey(task => task.CreatedByUserId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Restrict);

                e.HasOne(task => task.BoardColumn)
                    .WithMany(column => column.Tasks)
                    .HasForeignKey(task => task.BoardColumnId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Restrict);

                e.HasIndex(task => task.BoardColumnId);

                e.Property(task => task.IsArchived)
                    .IsRequired()
                    .HasDefaultValue(false);

                e.Property(task => task.ArchivedAt)
                    .IsRequired(false);

                e.HasOne<User>()
                    .WithMany()
                    .HasForeignKey(task => task.ArchivedByUserId)
                    .IsRequired(false)
                    .OnDelete(DeleteBehavior.Restrict);

                e.HasIndex(task => task.IsArchived);
                e.HasIndex(task => task.ArchivedByUserId);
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

                e.HasIndex(column => new
                {
                    column.BoardId,
                    column.Order
                }).IsUnique();
            });

            modelBuilder.Entity<TaskAssignee>(e =>
            {
                e.ToTable("TaskAssignees");
                e.HasKey(assignment => new
                {
                    assignment.TaskId,
                    assignment.UserId
                });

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

            
            modelBuilder.Entity<TimeEntry>(e =>
            {
                e.ToTable("TimeEntries");

                e.HasKey(entry => entry.Id);

                e.Property(entry => entry.StartTime)
                    .IsRequired();

                e.Property(entry => entry.EndTime)
                    .IsRequired(false);

                e.Property(entry => entry.Description)
                    .HasMaxLength(1000);

                e.Property(entry => entry.IsManualEntry)
                    .IsRequired()
                    .HasDefaultValue(false);

                e.HasOne(entry => entry.Task)
                    .WithMany(task => task.TimeEntries)
                    .HasForeignKey(entry => entry.TaskId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Cascade);

                e.HasOne(entry => entry.User)
                    .WithMany(user => user.TimeEntries)
                    .HasForeignKey(entry => entry.UserId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Restrict);

                e.HasIndex(entry => entry.TaskId);

                e.HasIndex(entry => new
                {
                    entry.UserId,
                    entry.StartTime
                });

                // One active timer per user
                e.HasIndex(entry => entry.UserId)
                    .IsUnique()
                    .HasFilter("[EndTime] IS NULL");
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

                e.HasIndex(subTask => new
                {
                    subTask.TaskId,
                    subTask.Position
                });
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

                e.HasOne(label => label.Project)
                    .WithMany(project => project.Labels)
                    .HasForeignKey(label => label.ProjectId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Cascade);

                e.HasIndex(label => new
                {
                    label.ProjectId,
                    label.Name
                }).IsUnique();
            });

            modelBuilder.Entity<TaskLabel>(e =>
            {
                e.ToTable("TaskLabels");
                e.HasKey(taskLabel => new
                {
                    taskLabel.TaskId,
                    taskLabel.LabelId
                });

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

                e.HasIndex(field => new
                {
                    field.ProjectId,
                    field.Name
                }).IsUnique();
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

                e.HasIndex(value => new
                {
                    value.TaskId,
                    value.CustomFieldId
                }).IsUnique();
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
                e.HasKey(team => team.Id);

                e.Property(team => team.Name)
                    .IsRequired()
                    .HasMaxLength(100);

                e.Property(team => team.Description)
                    .HasMaxLength(500);

                e.Property(team => team.CreatedAt)
                    .IsRequired();

                e.HasOne(team => team.Workspace)
                    .WithMany(workspace => workspace.Teams)
                    .HasForeignKey(team => team.WorkspaceId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Cascade);

                e.HasIndex(team => new
                {
                    team.WorkspaceId,
                    team.Name
                }).IsUnique();
            });

            modelBuilder.Entity<TeamMember>(e =>
            {
                e.ToTable("TeamMembers");
                e.HasKey(teamMember => new
                {
                    teamMember.TeamId,
                    teamMember.UserId
                });

                e.Property(teamMember => teamMember.JoinedAt)
                    .IsRequired();

                e.HasOne(teamMember => teamMember.Team)
                    .WithMany(team => team.TeamMembers)
                    .HasForeignKey(teamMember => teamMember.TeamId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Cascade);

                e.HasOne(teamMember => teamMember.User)
                    .WithMany(user => user.TeamMemberships)
                    .HasForeignKey(teamMember => teamMember.UserId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<ActivityLog>(e =>
            {
                e.ToTable("ActivityLogs");
                e.HasKey(activity => activity.Id);

                e.Property(activity => activity.ActorType)
                    .HasConversion<int>()
                    .IsRequired();

                e.Property(activity => activity.EntityType)
                    .HasConversion<int>()
                    .IsRequired();

                e.Property(activity => activity.ActionType)
                    .HasConversion<int>()
                    .IsRequired();

                e.Property(activity => activity.ActorName)
                    .HasMaxLength(100);

                e.Property(activity => activity.Description)
                    .IsRequired()
                    .HasMaxLength(1000);

                e.Property(activity => activity.OldValues);
                e.Property(activity => activity.NewValues);

                e.Property(activity => activity.CreatedAt)
                    .IsRequired();

                e.HasOne(activity => activity.Workspace)
                    .WithMany(workspace => workspace.ActivityLogs)
                    .HasForeignKey(activity => activity.WorkspaceId)
                    .IsRequired(false)
                    .OnDelete(DeleteBehavior.SetNull);

                e.HasOne(activity => activity.User)
                    .WithMany(user => user.ActivityLogs)
                    .HasForeignKey(activity => activity.UserId)
                    .IsRequired(false)
                    .OnDelete(DeleteBehavior.SetNull);

                e.HasIndex(activity => new
                {
                    activity.WorkspaceId,
                    activity.CreatedAt
                });

                e.HasIndex(activity => new
                {
                    activity.UserId,
                    activity.CreatedAt
                });

                e.HasIndex(activity => new
                {
                    activity.EntityType,
                    activity.EntityId
                });

                e.HasIndex(activity => new
                {
                    activity.ActionType,
                    activity.CreatedAt
                });
            });

            modelBuilder.Entity<Attachment>(e =>
            {
                e.ToTable("Attachments");
                e.HasKey(attachment => attachment.Id);

                e.Property(attachment => attachment.FileName)
                    .IsRequired()
                    .HasMaxLength(255);

                e.Property(attachment => attachment.StoredFileName)
                    .IsRequired()
                    .HasMaxLength(255);

                e.Property(attachment => attachment.StorageKey)
                    .IsRequired()
                    .HasMaxLength(1000);

                e.Property(attachment => attachment.ContentType)
                    .IsRequired()
                    .HasMaxLength(150);

                e.Property(attachment => attachment.FileSize)
                    .IsRequired();

                e.Property(attachment => attachment.UploadedAt)
                    .IsRequired();

                e.HasOne(attachment => attachment.Task)
                    .WithMany(task => task.Attachments)
                    .HasForeignKey(attachment => attachment.TaskId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Cascade);

                e.HasOne(attachment => attachment.UploadedByUser)
                    .WithMany(user => user.UploadedAttachments)
                    .HasForeignKey(attachment => attachment.UploadedByUserId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Restrict);

                e.HasIndex(attachment => attachment.TaskId);
                e.HasIndex(attachment => attachment.UploadedByUserId);

                e.HasIndex(attachment => attachment.StoredFileName)
                    .IsUnique();
            });

            modelBuilder.Entity<CommentReply>(e =>
            {
                e.ToTable("CommentReplies");
                e.HasKey(reply => reply.Id);

                e.Property(reply => reply.Content)
                    .IsRequired()
                    .HasMaxLength(4000);

                e.Property(reply => reply.CreatedAt)
                    .IsRequired();

                e.HasOne(reply => reply.Comment)
                    .WithMany(comment => comment.Replies)
                    .HasForeignKey(reply => reply.CommentId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Cascade);

                e.HasOne(reply => reply.User)
                    .WithMany(user => user.CommentReplies)
                    .HasForeignKey(reply => reply.UserId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Restrict);

                e.HasIndex(reply => reply.CommentId);
                e.HasIndex(reply => reply.UserId);
            });

            modelBuilder.Entity<WorkspaceInvitation>(e =>
            {
                e.ToTable("WorkspaceInvitations");
                e.HasKey(invitation => invitation.Id);

                e.HasOne(invitation => invitation.WorkSpace)
                    .WithMany(workspace => workspace.Invitations)
                    .HasForeignKey(invitation => invitation.WorkspaceId)
                    .OnDelete(DeleteBehavior.Cascade);

                e.HasOne(invitation => invitation.InvitedByUser)
                    .WithMany()
                    .HasForeignKey(invitation => invitation.InvitedByUserId)
                    .OnDelete(DeleteBehavior.Restrict);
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


            modelBuilder.Entity<TimeEntry>(e =>
            {
                e.ToTable("TimeEntries", table =>
                {
                    table.HasCheckConstraint(
                        "CK_TimeEntries_EndTime_After_StartTime",
                        "[EndTime] IS NULL OR [EndTime] > [StartTime]");
                });

                e.HasKey(x => x.Id)
                    .HasName("PK_TimeEntries");

                e.Property(x => x.Id)
                    .UseIdentityColumn();

                e.Property(x => x.TaskId)
                    .IsRequired();

                e.Property(x => x.UserId)
                    .IsRequired();

                e.Property(x => x.StartTime)
                    .HasColumnType("datetime2")
                    .IsRequired();

                e.Property(x => x.EndTime)
                    .HasColumnType("datetime2")
                    .IsRequired(false);

                e.Property(x => x.Description)
                    .HasMaxLength(1000)
                    .IsRequired(false);

                e.Property(x => x.IsManualEntry)
                    .HasDefaultValue(false)
                    .IsRequired();

                // Task relationship
                e.HasOne(x => x.Task)
                    .WithMany(x => x.TimeEntries)
                    .HasForeignKey(x => x.TaskId)
                    .OnDelete(DeleteBehavior.Cascade)
                    .HasConstraintName("FK_TimeEntries_Tasks");

                // User relationship
                e.HasOne(x => x.User)
                    .WithMany(x => x.TimeEntries)
                    .HasForeignKey(x => x.UserId)
                    .OnDelete(DeleteBehavior.NoAction)
                    .HasConstraintName("FK_TimeEntries_AspNetUsers");

                // Index 1
                e.HasIndex(x => x.TaskId)
                    .HasDatabaseName("IX_TimeEntries_TaskId");

                // Index 2
                e.HasIndex(x => new { x.UserId, x.StartTime })
                    .HasDatabaseName("IX_TimeEntries_UserId_StartTime");

                // Index 3: One active timer per user
                e.HasIndex(x => x.UserId)
                    .IsUnique()
                    .HasFilter("[EndTime] IS NULL")
                    .HasDatabaseName("IX_TimeEntries_UserId");
            });


        }
    }
}
