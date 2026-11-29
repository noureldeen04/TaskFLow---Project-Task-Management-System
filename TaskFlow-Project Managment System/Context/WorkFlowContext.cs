using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Models.Entities;

namespace TaskFlow_Project_Managment_System.Context
{
    public class WorkFlowContext : DbContext
    {
        public WorkFlowContext(DbContextOptions<WorkFlowContext> options) : base(options) { }


        public DbSet<User> Users { get; set; } 

        public DbSet<WorkSpace> WorkSpaces { get; set; }

        public DbSet<Project> Projects { get; set; }

        public DbSet<AllTask> Tasks { get; set; }

        public DbSet<ProjectPermissionSettings> ProjectPermissionSettings { get; set; }

        public DbSet<Board> Boards { get; set; }

        public DbSet<BoardColumn> BoardColumns { get; set; }



        // Nour-Zoubaa Connection string
        // "Data Source=ZOUBAA\\SQLEXPRESS;Initial Catalog=TaskFlowFP;Integrated Security=True;Connect Timeout=30;Encrypt=True;Trust Server Certificate=True;Application Intent=ReadWrite;Multi Subnet Failover=False;Command Timeout=30"
        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        {
            optionsBuilder.UseSqlServer("Data Source=ZOUBAA\\SQLEXPRESS;Initial Catalog=TaskFlowFP;Integrated Security=True;Connect Timeout=30;Encrypt=True;Trust Server Certificate=True;Application Intent=ReadWrite;Multi Subnet Failover=False;Command Timeout=30");
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);


            modelBuilder.Entity<User>(e =>
            {
                e.ToTable("users");
                e.HasKey(u => u.Id);
                e.HasIndex(u => u.Email);
                e.Property(u=>u.FullName).IsRequired().HasMaxLength(100);
                e.Property(u=>u.Email).IsRequired().HasMaxLength(250);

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
                e.HasKey(p =>  p.Id);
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
                .WithMany( p => p.CreatedProjects)
                .HasForeignKey(p => p.CreatedByUserId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);

                e.HasOne(p => p.PermissionSettings)
                    .WithOne(settings => settings.Project)
                    .HasForeignKey<ProjectPermissionSettings>(settings => settings.ProjectId)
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


                //relation with project 
                e.HasOne(t => t.projects)
                .WithMany(t => t.ProjectTasks)
                .HasForeignKey(t => t.ProjectId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);



                //relations with user table 
                        //Creation
                e.HasOne(t => t.CreatedByUser)
                .WithMany(t => t.CreatedTasks)
                .HasForeignKey(t => t.CreatedByUserId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);
                //Assign

                e.HasOne(t => t.AssignedToUser)
               .WithMany(t => t.AssignedTasks)
               .HasForeignKey(t => t.AssignedToUserId)
               .IsRequired(false)
               .OnDelete(DeleteBehavior.Restrict);

                e.HasOne(t => t.BoardColumn)
                .WithMany(c => c.Tasks)
                .HasForeignKey(t => t.BoardColumnId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);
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

                e.Property(c => c.Title)
                    .IsRequired()
                    .HasMaxLength(100);

                e.HasOne(c => c.Board)
                    .WithMany(b => b.Columns)
                    .HasForeignKey(c => c.BoardId)
                    .IsRequired()
                    .OnDelete(DeleteBehavior.Cascade);

                e.HasIndex(c => new { c.BoardId, c.Order });
            });


        }

    }
}
