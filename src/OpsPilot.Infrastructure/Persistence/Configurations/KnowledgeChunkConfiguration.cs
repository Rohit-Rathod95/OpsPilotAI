using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OpsPilot.Infrastructure.Persistence.Entities;

namespace OpsPilot.Infrastructure.Persistence.Configurations;

public sealed class KnowledgeChunkConfiguration
    : IEntityTypeConfiguration<KnowledgeChunk>
{
    public void Configure(EntityTypeBuilder<KnowledgeChunk> builder)
    {
        builder.ToTable("knowledge_chunks", table =>
        {
            table.HasCheckConstraint(
                "ck_knowledge_chunks_chunk_index_nonnegative",
                "chunk_index >= 0");
        });

        builder.HasKey(chunk => chunk.Id)
            .HasName("pk_knowledge_chunks");

        builder.Property(chunk => chunk.Id)
            .HasColumnName("id")
            .ValueGeneratedNever();

        builder.Property(chunk => chunk.DocumentId)
            .HasColumnName("document_id")
            .IsRequired();

        builder.Property(chunk => chunk.ChunkIndex)
            .HasColumnName("chunk_index")
            .IsRequired();

        builder.Property(chunk => chunk.Content)
            .HasColumnName("content")
            .IsRequired();

        builder.Property(chunk => chunk.Embedding)
            .HasColumnName("embedding")
            .HasColumnType("extensions.vector(1024)")
            .IsRequired();

        builder.Property(chunk => chunk.EmbeddingModel)
            .HasColumnName("embedding_model")
            .HasMaxLength(100)
            .IsRequired();

        builder.Property(chunk => chunk.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired();

        builder.HasIndex(chunk => new { chunk.DocumentId, chunk.ChunkIndex })
            .IsUnique()
            .HasDatabaseName("ux_knowledge_chunks_document_id_chunk_index");

        builder.HasIndex(chunk => chunk.EmbeddingModel)
            .HasDatabaseName("ix_knowledge_chunks_embedding_model");

        builder.HasOne(chunk => chunk.Document)
            .WithMany(document => document.Chunks)
            .HasForeignKey(chunk => chunk.DocumentId)
            .OnDelete(DeleteBehavior.Cascade)
            .HasConstraintName("fk_knowledge_chunks_knowledge_documents_document_id");
    }
}
