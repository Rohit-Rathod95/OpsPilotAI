namespace OpsPilot.API.Contracts.Knowledge;

/// <summary>Outcome and provider usage for one document ingestion request.</summary>
public sealed record KnowledgeDocumentIngestionResponse(
    Guid DocumentId,
    string DocumentTitle,
    string SourceIdentifier,
    string ContentHash,
    string Status,
    int ChunkCount,
    int EmbeddingsGenerated,
    string EmbeddingModel,
    int EmbeddingDimensions,
    long? TotalTokens,
    long DurationMilliseconds);
