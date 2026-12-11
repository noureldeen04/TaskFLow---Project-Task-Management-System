using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow_Project_Managment_System.Models.Entities;

namespace TaskFlow_Project_Managment_System.Data.Configuration
{
    public class CustomFieldConfiguration : IEntityTypeConfiguration<CustomField>
    {
        public void Configure(EntityTypeBuilder<CustomField> builder)
        {
            builder.ToTable("CustomFields");
            builder.HasKey(field => field.Id);

            builder.Property(field => field.Name)
                .IsRequired()
                .HasMaxLength(100);

            builder.Property(field => field.DataType)
                .HasConversion<int>()
                .IsRequired();

            builder.Property(field => field.IsRequired)
                .IsRequired();

            builder.HasOne(field => field.Project)
                .WithMany(project => project.CustomFields)
                .HasForeignKey(field => field.ProjectId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasIndex(field => new
            {
                field.ProjectId,
                field.Name
            }).IsUnique();
        }
    }
}
