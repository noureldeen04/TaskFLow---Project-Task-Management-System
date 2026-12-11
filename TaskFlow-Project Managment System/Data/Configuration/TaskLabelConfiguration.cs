using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow_Project_Managment_System.Models.Entities;

namespace TaskFlow_Project_Managment_System.Data.Configuration
{
    public class TaskLabelConfiguration : IEntityTypeConfiguration<TaskLabel>
    {
        public void Configure(EntityTypeBuilder<TaskLabel> builder)
        {
            builder.ToTable("TaskLabels");
            builder.HasKey(taskLabel => new
            {
                taskLabel.TaskId,
                taskLabel.LabelId
            });

            builder.HasOne(taskLabel => taskLabel.tasks)
                .WithMany(task => task.TaskLabels)
                .HasForeignKey(taskLabel => taskLabel.TaskId)
                .OnDelete(DeleteBehavior.NoAction);

            builder.HasOne(taskLabel => taskLabel.labels)
                .WithMany(label => label.TaskLabels)
                .HasForeignKey(taskLabel => taskLabel.LabelId)
                .OnDelete(DeleteBehavior.NoAction);
        }
    }
}
