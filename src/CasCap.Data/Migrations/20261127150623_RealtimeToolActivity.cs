using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CasCap.Migrations;

/// <inheritdoc />
public partial class _20261127150623_RealtimeToolActivity : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "tool_activity_json",
            schema: "agent_runtime",
            table: "realtime_calls",
            type: "jsonb",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "tool_activity_json",
            schema: "agent_runtime",
            table: "realtime_calls");
    }
}
