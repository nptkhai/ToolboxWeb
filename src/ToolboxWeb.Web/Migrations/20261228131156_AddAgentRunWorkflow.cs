using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ToolboxWeb.Web.Migrations
{
    /// <inheritdoc />
    public partial class AddAgentRunWorkflow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "ByItself",
                table: "AgentRuns",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<double>(
                name: "Cost",
                table: "AgentRuns",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Follow",
                table: "AgentRuns",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "WaitedSeconds",
                table: "AgentRuns",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "Workflow",
                table: "AgentRuns",
                type: "TEXT",
                maxLength: 20,
                nullable: false,
                defaultValue: "docs");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ByItself",
                table: "AgentRuns");

            migrationBuilder.DropColumn(
                name: "Cost",
                table: "AgentRuns");

            migrationBuilder.DropColumn(
                name: "Follow",
                table: "AgentRuns");

            migrationBuilder.DropColumn(
                name: "WaitedSeconds",
                table: "AgentRuns");

            migrationBuilder.DropColumn(
                name: "Workflow",
                table: "AgentRuns");
        }
    }
}
