using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow_Project_Managment_System.Models.Entities;

namespace TaskFlow_Project_Managment_System.Data.Configuration
{
    public class TaskCustomFieldValueConfiguration : IEntityTypeConfiguration<TaskCustomFieldValue>
    {
        public void Configure(EntityTypeBuilder<TaskCustomFieldValue> builder)
        {
            builder.ToTable("TaskCustomFieldValues");
            builder.HasKey(value => value.Id);

            builder.Property(value => value.Value)
                .HasMaxLength(4000);

            builder.HasOne(value => value.Task)
                .WithMany(task => task.customFieldValues)
                .HasForeignKey(value => value.TaskId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasOne(value => value.CustomField)
                .WithMany(field => field.TaskCustomFieldValues)
                .HasForeignKey(value => value.CustomFieldId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasIndex(value => new
            {
                value.TaskId,
                value.CustomFieldId
            }).IsUnique();
        }
    }
}
