using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow_Project_Managment_System.Models.Entities;

namespace TaskFlow_Project_Managment_System.Data.Configuration
{
    public class LabelConfiguration : IEntityTypeConfiguration<Label>
    {
        public void Configure(EntityTypeBuilder<Label> builder)
        {
            builder.ToTable("Labels");
            builder.HasKey(label => label.Id);

            builder.Property(label => label.Name)
                .IsRequired()
                .HasMaxLength(50);

            builder.Property(label => label.Color)
                .IsRequired()
                .HasMaxLength(7);

            builder.HasOne(label => label.Project)
                .WithMany(project => project.Labels)
                .HasForeignKey(label => label.ProjectId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasIndex(label => new
            {
                label.ProjectId,
                label.Name
            }).IsUnique();
        }
    }
}
