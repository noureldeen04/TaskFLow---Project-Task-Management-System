using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaskFlow_Project_Managment_System.Migrations
{
    /// <inheritdoc />
    public partial class TeamTOAttachment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ArchivedAt",
                table: "Tasks",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ArchivedByUserId",
                table: "Tasks",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsArchived",
                table: "Tasks",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "ArchivedAt",
                table: "Projects",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ArchivedByUserId",
                table: "Projects",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsArchived",
                table: "Projects",
                type: "bit",
                nullable: false,
                defaultValue: false);

            // ActivityLogs already exists in this database. Keep its old Action
            // column so the original activity text remains available.
            migrationBuilder.DropForeignKey(
                name: "FK_ActivityLogs_Workspaces_WorkspaceId",
                table: "ActivityLogs");

            migrationBuilder.DropForeignKey(
                name: "FK_ActivityLogs_users_UserId",
                table: "ActivityLogs");

            migrationBuilder.Sql(
                "UPDATE [ActivityLogs] SET [Description] = COALESCE(NULLIF([Description], N''), [Action], N'Legacy activity') WHERE [Description] IS NULL OR [Description] = N'';");

            migrationBuilder.AlterColumn<int>(
                name: "UserId",
                table: "ActivityLogs",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.AlterColumn<string>(
                name: "Description",
                table: "ActivityLogs",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ActorType",
                table: "ActivityLogs",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "ActorName",
                table: "ActivityLogs",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EntityType",
                table: "ActivityLogs",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "EntityId",
                table: "ActivityLogs",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "ActionType",
                table: "ActivityLogs",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "OldValues",
                table: "ActivityLogs",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NewValues",
                table: "ActivityLogs",
                type: "nvarchar(max)",
                nullable: true);

            // Convert the old text action to the closest matching enum value.
            // The original text remains in the Action column.
            migrationBuilder.Sql(
                "UPDATE [ActivityLogs] SET [ActionType] = CASE WHEN LOWER([Action]) LIKE N'%created%' OR LOWER([Action]) LIKE N'%create%' THEN 0 WHEN LOWER([Action]) LIKE N'%updated%' OR LOWER([Action]) LIKE N'%update%' THEN 1 WHEN LOWER([Action]) LIKE N'%deleted%' OR LOWER([Action]) LIKE N'%delete%' THEN 2 WHEN LOWER([Action]) LIKE N'%archived%' OR LOWER([Action]) LIKE N'%archive%' THEN 3 WHEN LOWER([Action]) LIKE N'%restored%' OR LOWER([Action]) LIKE N'%restore%' THEN 4 WHEN LOWER([Action]) LIKE N'%unassigned%' THEN 6 WHEN LOWER([Action]) LIKE N'%assigned%' THEN 5 WHEN LOWER([Action]) LIKE N'%uploaded%' THEN 7 WHEN LOWER([Action]) LIKE N'%downloaded%' THEN 8 WHEN LOWER([Action]) LIKE N'%added%' THEN 9 WHEN LOWER([Action]) LIKE N'%removed%' THEN 10 WHEN LOWER([Action]) LIKE N'%role%' THEN 11 WHEN LOWER([Action]) LIKE N'%moved%' THEN 12 WHEN LOWER([Action]) LIKE N'%status%' THEN 13 ELSE 0 END;");

            migrationBuilder.AddForeignKey(
                name: "FK_ActivityLogs_Workspaces_WorkspaceId",
                table: "ActivityLogs",
                column: "WorkspaceId",
                principalTable: "Workspaces",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_ActivityLogs_users_UserId",
                table: "ActivityLogs",
                column: "UserId",
                principalTable: "users",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.CreateTable(
                name: "Attachments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TaskId = table.Column<int>(type: "int", nullable: false),
                    UploadedByUserId = table.Column<int>(type: "int", nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    StoredFileName = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    StorageKey = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    FileSize = table.Column<long>(type: "bigint", nullable: false),
                    UploadedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    WorkSpaceId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Attachments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Attachments_Tasks_TaskId",
                        column: x => x.TaskId,
                        principalTable: "Tasks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Attachments_Workspaces_WorkSpaceId",
                        column: x => x.WorkSpaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Attachments_users_UploadedByUserId",
                        column: x => x.UploadedByUserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CommentReplies",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CommentId = table.Column<int>(type: "int", nullable: false),
                    UserId = table.Column<int>(type: "int", nullable: false),
                    Content = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommentReplies", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CommentReplies_Comments_CommentId",
                        column: x => x.CommentId,
                        principalTable: "Comments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CommentReplies_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TeamMembers",
                columns: table => new
                {
                    TeamId = table.Column<int>(type: "int", nullable: false),
                    UserId = table.Column<int>(type: "int", nullable: false),
                    Role = table.Column<int>(type: "int", nullable: false),
                    JoinedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeamMembers", x => new { x.TeamId, x.UserId });
                    table.ForeignKey(
                        name: "FK_TeamMembers_Teams_TeamId",
                        column: x => x.TeamId,
                        principalTable: "Teams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_TeamMembers_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            // Preserve the memberships currently stored in the old TeamUser table.
            migrationBuilder.Sql(
                "IF OBJECT_ID(N'dbo.TeamUser', N'U') IS NOT NULL INSERT INTO dbo.TeamMembers (TeamId, UserId, Role, JoinedAt) SELECT old.TeamsId, old.MembersId, 0, SYSUTCDATETIME() FROM dbo.TeamUser AS old WHERE EXISTS (SELECT 1 FROM dbo.Teams AS team WHERE team.Id = old.TeamsId) AND EXISTS (SELECT 1 FROM dbo.users AS [user] WHERE [user].Id = old.MembersId) AND NOT EXISTS (SELECT 1 FROM dbo.TeamMembers AS currentMember WHERE currentMember.TeamId = old.TeamsId AND currentMember.UserId = old.MembersId);");

            migrationBuilder.CreateIndex(
                name: "IX_Tasks_ArchivedByUserId",
                table: "Tasks",
                column: "ArchivedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Tasks_IsArchived",
                table: "Tasks",
                column: "IsArchived");

            migrationBuilder.CreateIndex(
                name: "IX_Projects_ArchivedByUserId",
                table: "Projects",
                column: "ArchivedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Projects_IsArchived",
                table: "Projects",
                column: "IsArchived");

            migrationBuilder.CreateIndex(
                name: "IX_ActivityLogs_ActionType_CreatedAt",
                table: "ActivityLogs",
                columns: new[] { "ActionType", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ActivityLogs_EntityType_EntityId",
                table: "ActivityLogs",
                columns: new[] { "EntityType", "EntityId" });

            migrationBuilder.CreateIndex(
                name: "IX_ActivityLogs_UserId_CreatedAt",
                table: "ActivityLogs",
                columns: new[] { "UserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ActivityLogs_WorkspaceId_CreatedAt",
                table: "ActivityLogs",
                columns: new[] { "WorkspaceId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Attachments_StoredFileName",
                table: "Attachments",
                column: "StoredFileName",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Attachments_TaskId",
                table: "Attachments",
                column: "TaskId");

            migrationBuilder.CreateIndex(
                name: "IX_Attachments_UploadedByUserId",
                table: "Attachments",
                column: "UploadedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Attachments_WorkSpaceId",
                table: "Attachments",
                column: "WorkSpaceId");

            migrationBuilder.CreateIndex(
                name: "IX_CommentReplies_CommentId",
                table: "CommentReplies",
                column: "CommentId");

            migrationBuilder.CreateIndex(
                name: "IX_CommentReplies_UserId",
                table: "CommentReplies",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_TeamMembers_UserId",
                table: "TeamMembers",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_Teams_WorkspaceId_Name",
                table: "Teams",
                columns: new[] { "WorkspaceId", "Name" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Projects_users_ArchivedByUserId",
                table: "Projects",
                column: "ArchivedByUserId",
                principalTable: "users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Tasks_users_ArchivedByUserId",
                table: "Tasks",
                column: "ArchivedByUserId",
                principalTable: "users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Projects_users_ArchivedByUserId",
                table: "Projects");

            migrationBuilder.DropForeignKey(
                name: "FK_Tasks_users_ArchivedByUserId",
                table: "Tasks");

            migrationBuilder.DropForeignKey(
                name: "FK_ActivityLogs_Workspaces_WorkspaceId",
                table: "ActivityLogs");

            migrationBuilder.DropForeignKey(
                name: "FK_ActivityLogs_users_UserId",
                table: "ActivityLogs");

            migrationBuilder.DropIndex("IX_Tasks_ArchivedByUserId", "Tasks");
            migrationBuilder.DropIndex("IX_Tasks_IsArchived", "Tasks");
            migrationBuilder.DropIndex("IX_Projects_ArchivedByUserId", "Projects");
            migrationBuilder.DropIndex("IX_Projects_IsArchived", "Projects");
            migrationBuilder.DropIndex("IX_ActivityLogs_ActionType_CreatedAt", "ActivityLogs");
            migrationBuilder.DropIndex("IX_ActivityLogs_EntityType_EntityId", "ActivityLogs");
            migrationBuilder.DropIndex("IX_ActivityLogs_UserId_CreatedAt", "ActivityLogs");
            migrationBuilder.DropIndex("IX_ActivityLogs_WorkspaceId_CreatedAt", "ActivityLogs");
            migrationBuilder.DropIndex("IX_Teams_WorkspaceId_Name", "Teams");

            migrationBuilder.DropTable("Attachments");
            migrationBuilder.DropTable("CommentReplies");
            migrationBuilder.DropTable("TeamMembers");

            migrationBuilder.DropColumn("ArchivedAt", "Tasks");
            migrationBuilder.DropColumn("ArchivedByUserId", "Tasks");
            migrationBuilder.DropColumn("IsArchived", "Tasks");
            migrationBuilder.DropColumn("ArchivedAt", "Projects");
            migrationBuilder.DropColumn("ArchivedByUserId", "Projects");
            migrationBuilder.DropColumn("IsArchived", "Projects");

            migrationBuilder.DropColumn("ActorType", "ActivityLogs");
            migrationBuilder.DropColumn("ActorName", "ActivityLogs");
            migrationBuilder.DropColumn("EntityType", "ActivityLogs");
            migrationBuilder.DropColumn("EntityId", "ActivityLogs");
            migrationBuilder.DropColumn("ActionType", "ActivityLogs");
            migrationBuilder.DropColumn("OldValues", "ActivityLogs");
            migrationBuilder.DropColumn("NewValues", "ActivityLogs");

            migrationBuilder.AlterColumn<int>(
                name: "UserId",
                table: "ActivityLogs",
                type: "int",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Description",
                table: "ActivityLogs",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(1000)",
                oldMaxLength: 1000);

            migrationBuilder.AddForeignKey(
                name: "FK_ActivityLogs_Workspaces_WorkspaceId",
                table: "ActivityLogs",
                column: "WorkspaceId",
                principalTable: "Workspaces",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_ActivityLogs_users_UserId",
                table: "ActivityLogs",
                column: "UserId",
                principalTable: "users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
