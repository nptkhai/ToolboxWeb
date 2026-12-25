using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ToolboxWeb.Web.Migrations
{
    /// <inheritdoc />
    public partial class AddSync : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ChangedAtUtc",
                table: "QuickLinks",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<Guid>(
                name: "SyncId",
                table: "QuickLinks",
                type: "TEXT",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<DateTime>(
                name: "ChangedAtUtc",
                table: "PromptTemplates",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<Guid>(
                name: "SyncId",
                table: "PromptTemplates",
                type: "TEXT",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<DateTime>(
                name: "ChangedAtUtc",
                table: "Notes",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<Guid>(
                name: "SyncId",
                table: "Notes",
                type: "TEXT",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<DateTime>(
                name: "ChangedAtUtc",
                table: "FocusSessions",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<Guid>(
                name: "SyncId",
                table: "FocusSessions",
                type: "TEXT",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<DateTime>(
                name: "ChangedAtUtc",
                table: "ChecklistItems",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<Guid>(
                name: "SyncId",
                table: "ChecklistItems",
                type: "TEXT",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "SyncId",
                table: "ActivityLogs",
                type: "TEXT",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            // Rows from before get their key and change time now, before the unique indexes below. The
            // key is a random (version 4) GUID written the way EF Core stores one: upper case, with dashes.
            const string newKey = "hex(randomblob(4)) || '-' || hex(randomblob(2)) || '-4' || substr(hex(randomblob(2)), 2) || '-' || "
                + "substr('89AB', 1 + (abs(random()) % 4), 1) || substr(hex(randomblob(2)), 2) || '-' || hex(randomblob(6))";
            foreach (var (table, changedAt) in new[]
            {
                ("Notes", "COALESCE(\"UpdatedAt\", \"CreatedAt\")"),
                ("PromptTemplates", "COALESCE(\"UpdatedAt\", \"CreatedAt\")"),
                ("ChecklistItems", "COALESCE(\"CompletedAt\", \"CreatedAt\")"),
                ("FocusSessions", "\"CompletedAt\""),
                ("QuickLinks", "\"CreatedAt\"")
            })
            {
                migrationBuilder.Sql($"UPDATE \"{table}\" SET \"SyncId\" = {newKey}, \"ChangedAtUtc\" = {changedAt};");
            }

            migrationBuilder.Sql($"UPDATE \"ActivityLogs\" SET \"SyncId\" = {newKey};");

            migrationBuilder.CreateTable(
                name: "SyncBaseItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    UserId = table.Column<string>(type: "TEXT", nullable: false),
                    Kind = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    Key = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    LocalHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    RemoteHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SyncBaseItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SyncBaseItems_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SyncConflicts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    UserId = table.Column<string>(type: "TEXT", nullable: false),
                    Kind = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    Key = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    WasLocal = table.Column<bool>(type: "INTEGER", nullable: false),
                    Data = table.Column<string>(type: "TEXT", nullable: false),
                    ChangedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SyncConflicts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SyncConflicts_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SyncDevices",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    UserId = table.Column<string>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    TokenHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    DeviceId = table.Column<string>(type: "TEXT", maxLength: 80, nullable: true),
                    AppVersion = table.Column<string>(type: "TEXT", maxLength: 40, nullable: true),
                    Counter = table.Column<long>(type: "INTEGER", nullable: false),
                    ReviewNext = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastSeenAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    LastSyncAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SyncDevices", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SyncDevices_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SyncRequests",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    UserId = table.Column<string>(type: "TEXT", nullable: false),
                    SyncDeviceId = table.Column<int>(type: "INTEGER", nullable: false),
                    Kind = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    BackupId = table.Column<string>(type: "TEXT", maxLength: 80, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    AnsweredAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    Outcome = table.Column<string>(type: "TEXT", maxLength: 20, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SyncRequests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SyncRequests_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SyncRequests_SyncDevices_SyncDeviceId",
                        column: x => x.SyncDeviceId,
                        principalTable: "SyncDevices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_QuickLinks_UserId_SyncId",
                table: "QuickLinks",
                columns: new[] { "UserId", "SyncId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PromptTemplates_UserId_SyncId",
                table: "PromptTemplates",
                columns: new[] { "UserId", "SyncId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Notes_UserId_SyncId",
                table: "Notes",
                columns: new[] { "UserId", "SyncId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FocusSessions_UserId_SyncId",
                table: "FocusSessions",
                columns: new[] { "UserId", "SyncId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChecklistItems_UserId_SyncId",
                table: "ChecklistItems",
                columns: new[] { "UserId", "SyncId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ActivityLogs_UserId_SyncId",
                table: "ActivityLogs",
                columns: new[] { "UserId", "SyncId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SyncBaseItems_UserId_Kind_Key",
                table: "SyncBaseItems",
                columns: new[] { "UserId", "Kind", "Key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SyncConflicts_UserId_CreatedAt",
                table: "SyncConflicts",
                columns: new[] { "UserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_SyncDevices_TokenHash",
                table: "SyncDevices",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SyncDevices_UserId",
                table: "SyncDevices",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_SyncRequests_SyncDeviceId",
                table: "SyncRequests",
                column: "SyncDeviceId");

            migrationBuilder.CreateIndex(
                name: "IX_SyncRequests_UserId_CreatedAt",
                table: "SyncRequests",
                columns: new[] { "UserId", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SyncBaseItems");

            migrationBuilder.DropTable(
                name: "SyncConflicts");

            migrationBuilder.DropTable(
                name: "SyncRequests");

            migrationBuilder.DropTable(
                name: "SyncDevices");

            migrationBuilder.DropIndex(
                name: "IX_QuickLinks_UserId_SyncId",
                table: "QuickLinks");

            migrationBuilder.DropIndex(
                name: "IX_PromptTemplates_UserId_SyncId",
                table: "PromptTemplates");

            migrationBuilder.DropIndex(
                name: "IX_Notes_UserId_SyncId",
                table: "Notes");

            migrationBuilder.DropIndex(
                name: "IX_FocusSessions_UserId_SyncId",
                table: "FocusSessions");

            migrationBuilder.DropIndex(
                name: "IX_ChecklistItems_UserId_SyncId",
                table: "ChecklistItems");

            migrationBuilder.DropIndex(
                name: "IX_ActivityLogs_UserId_SyncId",
                table: "ActivityLogs");

            migrationBuilder.DropColumn(
                name: "ChangedAtUtc",
                table: "QuickLinks");

            migrationBuilder.DropColumn(
                name: "SyncId",
                table: "QuickLinks");

            migrationBuilder.DropColumn(
                name: "ChangedAtUtc",
                table: "PromptTemplates");

            migrationBuilder.DropColumn(
                name: "SyncId",
                table: "PromptTemplates");

            migrationBuilder.DropColumn(
                name: "ChangedAtUtc",
                table: "Notes");

            migrationBuilder.DropColumn(
                name: "SyncId",
                table: "Notes");

            migrationBuilder.DropColumn(
                name: "ChangedAtUtc",
                table: "FocusSessions");

            migrationBuilder.DropColumn(
                name: "SyncId",
                table: "FocusSessions");

            migrationBuilder.DropColumn(
                name: "ChangedAtUtc",
                table: "ChecklistItems");

            migrationBuilder.DropColumn(
                name: "SyncId",
                table: "ChecklistItems");

            migrationBuilder.DropColumn(
                name: "SyncId",
                table: "ActivityLogs");
        }
    }
}
