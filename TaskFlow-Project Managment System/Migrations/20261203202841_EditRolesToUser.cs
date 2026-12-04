using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaskFlow_Project_Managment_System.Migrations
{
    /// <inheritdoc />
    public partial class EditRolesToUser : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Role",
                table: "TeamMembers");

            migrationBuilder.AddColumn<int>(
                name: "WorkspaceRole",
                table: "users",
                type: "int",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "WorkspaceRole",
                table: "users");

            migrationBuilder.AddColumn<int>(
                name: "Role",
                table: "TeamMembers",
                type: "int",
                nullable: false,
                defaultValue: 0);
        }
    }
}
