using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow_Project_Managment_System.Models.Entities;

namespace TaskFlow_Project_Managment_System.Data.Configuration
{
    public class ProjectPermissionSettingsConfiguration : IEntityTypeConfiguration<ProjectPermissionSettings>
    {
        public void Configure(EntityTypeBuilder<ProjectPermissionSettings> builder)
        {
            builder.ToTable("ProjectPermissionSettings");
            builder.HasKey(settings => settings.ProjectId);

            builder.Property(settings => settings.ViewAccess).IsRequired();
            builder.Property(settings => settings.EditAccess).IsRequired();
            builder.Property(settings => settings.UpdatedAt).IsRequired();
        }
    }
}
