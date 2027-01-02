namespace OpsPilot.API.Contracts.Knowledge;

/// <summary>Stored document metadata and vector-free chunk summaries.</summary>
public sealed record KnowledgeDocumentDetailsResponse(
    Guid Id,
    string Title,
    string Source,
    string ContentHash,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    int ChunkCount,
    IReadOnlyList<KnowledgeChunkMetadataResponse> Chunks);

/// <summary>Metadata for one stored chunk, without content or vector values.</summary>
public sealed record KnowledgeChunkMetadataResponse(
    int ChunkIndex,
    string EmbeddingModel,
    int EmbeddingDimensions,
    int ContentLength,
    DateTimeOffset CreatedAt);
