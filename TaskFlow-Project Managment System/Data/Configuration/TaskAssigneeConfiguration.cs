using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow_Project_Managment_System.Models.Entities;

namespace TaskFlow_Project_Managment_System.Data.Configuration
{
    public class TaskAssigneeConfiguration : IEntityTypeConfiguration<TaskAssignee>
    {
        public void Configure(EntityTypeBuilder<TaskAssignee> builder)
        {
            builder.ToTable("TaskAssignees");
            builder.HasKey(assignment => new
            {
                assignment.TaskId,
                assignment.UserId
            });

            builder.Property(assignment => assignment.AssignedAt)
                .IsRequired();

            builder.HasOne(assignment => assignment.Task)
                .WithMany(task => task.TaskAssignees)
                .HasForeignKey(assignment => assignment.TaskId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasOne(assignment => assignment.User)
                .WithMany(user => user.TaskAssignments)
                .HasForeignKey(assignment => assignment.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
