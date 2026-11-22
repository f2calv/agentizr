using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CasCap.Migrations;

/// <inheritdoc />
public partial class _20261122035334_DocumentAccessAndRetention : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "allow_conversation_retention",
            schema: "agent_runtime",
            table: "knowledge_documents",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<int>(
            name: "policy_revision",
            schema: "agent_runtime",
            table: "knowledge_documents",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<bool>(
            name: "public_reference",
            schema: "agent_runtime",
            table: "knowledge_documents",
            type: "boolean",
            nullable: false,
            defaultValue: false);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "allow_conversation_retention",
            schema: "agent_runtime",
            table: "knowledge_documents");

        migrationBuilder.DropColumn(
            name: "policy_revision",
            schema: "agent_runtime",
            table: "knowledge_documents");

        migrationBuilder.DropColumn(
            name: "public_reference",
            schema: "agent_runtime",
            table: "knowledge_documents");
    }
}
