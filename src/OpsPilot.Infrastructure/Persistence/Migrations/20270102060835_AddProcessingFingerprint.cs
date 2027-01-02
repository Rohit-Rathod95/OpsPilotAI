using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OpsPilot.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddProcessingFingerprint : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "processing_fingerprint",
                schema: "opspilot",
                table: "knowledge_documents",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_knowledge_documents_processing_fingerprint_sha256",
                schema: "opspilot",
                table: "knowledge_documents",
                sql: "processing_fingerprint IS NULL OR processing_fingerprint ~ '^[0-9a-f]{64}$'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_knowledge_documents_processing_fingerprint_sha256",
                schema: "opspilot",
                table: "knowledge_documents");

            migrationBuilder.DropColumn(
                name: "processing_fingerprint",
                schema: "opspilot",
                table: "knowledge_documents");
        }
    }
}
