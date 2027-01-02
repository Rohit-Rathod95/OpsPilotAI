using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Pgvector;

#nullable disable

namespace OpsPilot.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialKnowledgeSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "opspilot");

            migrationBuilder.CreateTable(
                name: "knowledge_documents",
                schema: "opspilot",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    source = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    content_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_knowledge_documents", x => x.id);
                    table.CheckConstraint("ck_knowledge_documents_content_hash_sha256", "content_hash ~ '^[0-9A-Fa-f]{64}$'");
                });

            migrationBuilder.CreateTable(
                name: "knowledge_chunks",
                schema: "opspilot",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    chunk_index = table.Column<int>(type: "integer", nullable: false),
                    content = table.Column<string>(type: "text", nullable: false),
                    embedding = table.Column<Vector>(type: "extensions.vector(1024)", nullable: false),
                    embedding_model = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_knowledge_chunks", x => x.id);
                    table.CheckConstraint("ck_knowledge_chunks_chunk_index_nonnegative", "chunk_index >= 0");
                    table.ForeignKey(
                        name: "fk_knowledge_chunks_knowledge_documents_document_id",
                        column: x => x.document_id,
                        principalSchema: "opspilot",
                        principalTable: "knowledge_documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_knowledge_chunks_embedding_model",
                schema: "opspilot",
                table: "knowledge_chunks",
                column: "embedding_model");

            migrationBuilder.CreateIndex(
                name: "ux_knowledge_chunks_document_id_chunk_index",
                schema: "opspilot",
                table: "knowledge_chunks",
                columns: new[] { "document_id", "chunk_index" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_knowledge_documents_source",
                schema: "opspilot",
                table: "knowledge_documents",
                column: "source",
                unique: true);

            migrationBuilder.Sql(
                "ALTER TABLE opspilot.knowledge_documents " +
                "ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql(
                "ALTER TABLE opspilot.knowledge_chunks " +
                "ENABLE ROW LEVEL SECURITY;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "knowledge_chunks",
                schema: "opspilot");

            migrationBuilder.DropTable(
                name: "knowledge_documents",
                schema: "opspilot");
        }
    }
}
