using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow_Project_Managment_System.Models.Entities;

namespace TaskFlow_Project_Managment_System.Data.Configuration
{
    public class SubTaskConfiguration : IEntityTypeConfiguration<SubTask>
    {
        public void Configure(EntityTypeBuilder<SubTask> builder)
        {
            builder.ToTable("Subtasks");
            builder.HasKey(subTask => subTask.Id);

            builder.Property(subTask => subTask.Title)
                .IsRequired()
                .HasMaxLength(200);

            builder.Property(subTask => subTask.IsCompleted)
                .IsRequired();

            builder.HasOne(subTask => subTask.Task)
                .WithMany(task => task.subtasks)
                .HasForeignKey(subTask => subTask.TaskId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasIndex(subTask => new
            {
                subTask.TaskId,
                subTask.Position
            });
        }
    }
}
