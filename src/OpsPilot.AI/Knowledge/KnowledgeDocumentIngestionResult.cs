namespace OpsPilot.AI.Knowledge;

public sealed record KnowledgeDocumentIngestionResult(
    Guid DocumentId,
    string DocumentTitle,
    string SourceIdentifier,
    string ContentHash,
    KnowledgeDocumentIngestionStatus Status,
    int ChunkCount,
    int EmbeddingsGenerated,
    string EmbeddingModel,
    int EmbeddingDimensions,
    long? TotalTokens,
    long DurationMilliseconds);
