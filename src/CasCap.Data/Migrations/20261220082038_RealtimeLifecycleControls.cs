using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CasCap.Migrations;

/// <inheritdoc />
public partial class _20261220082038_RealtimeLifecycleControls : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "lifecycle_json",
            schema: "agent_runtime",
            table: "realtime_calls",
            type: "jsonb",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "lifecycle_revision",
            schema: "agent_runtime",
            table: "realtime_calls",
            type: "bigint",
            nullable: false,
            defaultValue: 0L);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "lifecycle_json",
            schema: "agent_runtime",
            table: "realtime_calls");

        migrationBuilder.DropColumn(
            name: "lifecycle_revision",
            schema: "agent_runtime",
            table: "realtime_calls");
    }
}
