using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Models.Entities;

namespace TaskFlow_Project_Managment_System.Data.Configuration
{
    public class AllTaskConfiguration : IEntityTypeConfiguration<AllTask>
    {
        public void Configure(EntityTypeBuilder<AllTask> builder)
        {
            builder.ToTable("Tasks");
            builder.HasKey(task => task.Id);

            builder.Property(task => task.Title)
                .IsRequired()
                .HasMaxLength(200);

            builder.Property(task => task.Description)
                .HasMaxLength(4000);

            builder.Property(task => task.Priority)
                .HasConversion<int>()
                .IsRequired();

            builder.Property(task => task.EstimatedTime)
                .HasPrecision(8, 2);

            builder.HasOne(task => task.projects)
                .WithMany(project => project.ProjectTasks)
                .HasForeignKey(task => task.ProjectId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasIndex(task => task.ProjectId);

            builder.Property(task => task.Position)
                .IsRequired()
                .HasDefaultValue(0);

            builder.HasIndex(task => new
            {
                task.BoardColumnId,
                task.Position
            });

            builder.HasOne(task => task.CreatedByUser)
                .WithMany(user => user.CreatedTasks)
                .HasForeignKey(task => task.CreatedByUserId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(task => task.BoardColumn)
                .WithMany(column => column.Tasks)
                .HasForeignKey(task => task.BoardColumnId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasIndex(task => task.BoardColumnId);

            builder.Property(task => task.IsArchived)
                .IsRequired()
                .HasDefaultValue(false);

            builder.Property(task => task.ArchivedAt)
                .IsRequired(false);

            builder.HasOne<User>()
                .WithMany()
                .HasForeignKey(task => task.ArchivedByUserId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasIndex(task => task.IsArchived);
            builder.HasIndex(task => task.ArchivedByUserId);
        }
    }
}
