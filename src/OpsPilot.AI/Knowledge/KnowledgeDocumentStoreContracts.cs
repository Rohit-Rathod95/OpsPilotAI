namespace OpsPilot.AI.Knowledge;

public enum KnowledgeDocumentIngestionStatus
{
    Created,
    Updated,
    Skipped
}

public sealed record StoredKnowledgeChunk(
    int ChunkIndex,
    string Content,
    string EmbeddingModel,
    int EmbeddingDimensions,
    DateTimeOffset CreatedAt)
{
    public int ContentLength => Content.Length;
}

public sealed record KnowledgeChunkContent(
    int ChunkIndex,
    string Content);

public sealed record StoredKnowledgeDocument(
    Guid Id,
    string Title,
    string Source,
    string ContentHash,
    string? ProcessingFingerprint,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<StoredKnowledgeChunk> Chunks);

public sealed record KnowledgeDocumentListItem(
    Guid Id,
    string Title,
    string Source,
    string ContentHash,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    int ChunkCount);

public sealed record KnowledgeDocumentPage(
    IReadOnlyList<KnowledgeDocumentListItem> Items,
    int Page,
    int PageSize,
    int TotalCount);

public sealed record KnowledgeChunkWrite(
    int ChunkIndex,
    string Content,
    float[] Embedding);

public sealed record KnowledgeDocumentWrite(
    string Title,
    string Source,
    string ContentHash,
    string ProcessingFingerprint,
    string EmbeddingModel,
    int EmbeddingDimensions,
    DateTimeOffset Timestamp,
    IReadOnlyList<KnowledgeChunkWrite> Chunks);

public sealed record KnowledgeDocumentCommitResult(
    KnowledgeDocumentIngestionStatus Status,
    StoredKnowledgeDocument Document);

public interface IKnowledgeDocumentStore
{
    Task<StoredKnowledgeDocument?> GetBySourceAsync(
        string source,
        CancellationToken cancellationToken);

    Task<StoredKnowledgeDocument?> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken);

    Task<KnowledgeDocumentPage> GetPageAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken);

    Task<KnowledgeDocumentCommitResult> CommitAsync(
        KnowledgeDocumentWrite document,
        CancellationToken cancellationToken);
}
