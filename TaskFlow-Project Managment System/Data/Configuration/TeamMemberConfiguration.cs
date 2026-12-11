using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow_Project_Managment_System.Models.Entities;

namespace TaskFlow_Project_Managment_System.Data.Configuration
{
    public class TeamMemberConfiguration : IEntityTypeConfiguration<TeamMember>
    {
        public void Configure(EntityTypeBuilder<TeamMember> builder)
        {
            builder.ToTable("TeamMembers");
            builder.HasKey(teamMember => new
            {
                teamMember.TeamId,
                teamMember.UserId
            });

            builder.Property(teamMember => teamMember.JoinedAt)
                .IsRequired();

            builder.HasOne(teamMember => teamMember.Team)
                .WithMany(team => team.TeamMembers)
                .HasForeignKey(teamMember => teamMember.TeamId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasOne(teamMember => teamMember.User)
                .WithMany(user => user.TeamMemberships)
                .HasForeignKey(teamMember => teamMember.UserId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
