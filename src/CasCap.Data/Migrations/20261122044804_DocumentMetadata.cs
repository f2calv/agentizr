using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CasCap.Migrations;

/// <inheritdoc />
public partial class _20261122044804_DocumentMetadata : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "metadata_json",
            schema: "agent_runtime",
            table: "knowledge_documents",
            type: "jsonb",
            nullable: false,
            defaultValue: "{}");

        migrationBuilder.Sql("""
            WITH latest AS (
                SELECT DISTINCT ON (generation.tenant_id, generation.collection_id, generation.document_id)
                    generation.tenant_id, generation.collection_id, generation.document_id,
                    jsonb_strip_nulls(jsonb_build_object(
                        'language', approval.assessment_json -> 'language',
                        'documentType', approval.assessment_json -> 'documentType',
                        'edition', approval.assessment_json -> 'edition',
                        'cefrLevel', approval.assessment_json -> 'cefrLevel')) AS metadata
                FROM agent_runtime.document_approvals approval
                JOIN agent_runtime.document_markdown_generations generation
                    ON generation.tenant_id = approval.tenant_id AND generation.id = approval.generation_id
                ORDER BY generation.tenant_id, generation.collection_id, generation.document_id,
                    approval.recorded_at_utc DESC, generation.created_at_utc DESC, generation.id, approval.revision DESC
            )
            UPDATE agent_runtime.knowledge_documents document
            SET metadata_json = latest.metadata, policy_revision = document.policy_revision + 1
            FROM latest
            WHERE document.tenant_id = latest.tenant_id AND document.collection_id = latest.collection_id
                AND document.id = latest.document_id AND latest.metadata <> '{}'::jsonb;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "metadata_json",
            schema: "agent_runtime",
            table: "knowledge_documents");
    }
}
