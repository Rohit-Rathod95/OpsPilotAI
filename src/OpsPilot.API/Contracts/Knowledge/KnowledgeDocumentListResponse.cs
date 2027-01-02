namespace OpsPilot.API.Contracts.Knowledge;

/// <summary>A bounded page of stored knowledge document metadata.</summary>
public sealed record KnowledgeDocumentListResponse(
    int Page,
    int PageSize,
    int TotalCount,
    IReadOnlyList<KnowledgeDocumentListItemResponse> Documents);

/// <summary>Metadata for one item in a document list.</summary>
public sealed record KnowledgeDocumentListItemResponse(
    Guid Id,
    string Title,
    string Source,
    string ContentHash,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    int ChunkCount);
