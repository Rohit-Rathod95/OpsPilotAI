using Pgvector;

namespace OpsPilot.Infrastructure.Persistence.Entities;

public sealed class KnowledgeChunk
{
    public required Guid Id { get; set; }

    public required Guid DocumentId { get; set; }

    public required int ChunkIndex { get; set; }

    public required string Content { get; set; }

    public required Vector Embedding { get; set; }

    public required string EmbeddingModel { get; set; }

    public required DateTimeOffset CreatedAt { get; set; }

    public KnowledgeDocument Document { get; set; } = null!;
}
