using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OpsPilot.Infrastructure.Persistence.Entities;

namespace OpsPilot.Infrastructure.Persistence.Configurations;

public sealed class KnowledgeDocumentConfiguration
    : IEntityTypeConfiguration<KnowledgeDocument>
{
    public void Configure(EntityTypeBuilder<KnowledgeDocument> builder)
    {
        builder.ToTable("knowledge_documents", table =>
        {
            table.HasCheckConstraint(
                "ck_knowledge_documents_content_hash_sha256",
                "content_hash ~ '^[0-9A-Fa-f]{64}$'");
            table.HasCheckConstraint(
                "ck_knowledge_documents_processing_fingerprint_sha256",
                "processing_fingerprint IS NULL OR " +
                "processing_fingerprint ~ '^[0-9a-f]{64}$'");
        });

        builder.HasKey(document => document.Id)
            .HasName("pk_knowledge_documents");

        builder.Property(document => document.Id)
            .HasColumnName("id")
            .ValueGeneratedNever();

        builder.Property(document => document.Title)
            .HasColumnName("title")
            .HasMaxLength(250)
            .IsRequired();

        builder.Property(document => document.Source)
            .HasColumnName("source")
            .HasMaxLength(500)
            .IsRequired();

        builder.HasIndex(document => document.Source)
            .IsUnique()
            .HasDatabaseName("ux_knowledge_documents_source");

        builder.Property(document => document.ContentHash)
            .HasColumnName("content_hash")
            .HasMaxLength(64)
            .IsRequired();

        builder.Property(document => document.ProcessingFingerprint)
            .HasColumnName("processing_fingerprint")
            .HasMaxLength(64);

        builder.Property(document => document.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired();

        builder.Property(document => document.UpdatedAt)
            .HasColumnName("updated_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired();
    }
}
