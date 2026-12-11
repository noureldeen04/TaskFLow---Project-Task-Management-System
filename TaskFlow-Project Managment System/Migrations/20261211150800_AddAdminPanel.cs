using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaskFlow_Project_Managment_System.Migrations
{
    /// <inheritdoc />
    public partial class AddAdminPanel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BillingRecords",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    WorkspaceId = table.Column<int>(type: "int", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    PaidAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RecordedByUserId = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BillingRecords", x => x.Id);
                    table.CheckConstraint("CK_BillingRecords_Amount", "[Amount] >= 0");
                    table.ForeignKey(
                        name: "FK_BillingRecords_AspNetUsers_RecordedByUserId",
                        column: x => x.RecordedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BillingRecords_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SystemSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    AllowPublicRegistration = table.Column<bool>(type: "bit", nullable: false),
                    MaxAttachmentSizeMb = table.Column<int>(type: "int", nullable: false),
                    MaintenanceMessage = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    DefaultPlan = table.Column<int>(type: "int", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SystemSettings", x => x.Id);
                    table.CheckConstraint("CK_SystemSettings_MaxAttachmentSizeMb", "[MaxAttachmentSizeMb] BETWEEN 1 AND 95");
                    table.CheckConstraint("CK_SystemSettings_Singleton", "[Id] = 1");
                });

            migrationBuilder.CreateTable(
                name: "WorkspaceSubscriptions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    WorkspaceId = table.Column<int>(type: "int", nullable: false),
                    Plan = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RenewsAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkspaceSubscriptions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WorkspaceSubscriptions_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "SystemSettings",
                columns: new[] { "Id", "AllowPublicRegistration", "DefaultPlan", "MaintenanceMessage", "MaxAttachmentSizeMb", "UpdatedAt", "UpdatedByUserId" },
                values: new object[] { 1, true, 0, null, 10, new DateTime(2026, 12, 11, 0, 0, 0, 0, DateTimeKind.Utc), null });

            migrationBuilder.CreateIndex(
                name: "IX_BillingRecords_RecordedByUserId",
                table: "BillingRecords",
                column: "RecordedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_BillingRecords_WorkspaceId_PaidAt",
                table: "BillingRecords",
                columns: new[] { "WorkspaceId", "PaidAt" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkspaceSubscriptions_WorkspaceId",
                table: "WorkspaceSubscriptions",
                column: "WorkspaceId",
                unique: true);

            // Workspaces that exist before plans are introduced keep working without limits (Business, active).
            // Admins can move them to another plan in the Admin Panel.
            migrationBuilder.Sql(@"
INSERT INTO [WorkspaceSubscriptions] ([WorkspaceId], [Plan], [Status], [StartedAt], [RenewsAt], [Notes], [UpdatedAt])
SELECT [Id], 2, 0, SYSUTCDATETIME(), NULL, N'Existing workspace: kept on Business when plans were introduced.', SYSUTCDATETIME()
FROM [Workspaces];");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BillingRecords");

            migrationBuilder.DropTable(
                name: "SystemSettings");

            migrationBuilder.DropTable(
                name: "WorkspaceSubscriptions");
        }
    }
}
