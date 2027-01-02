namespace OpsPilot.Infrastructure.Persistence.Entities;

public sealed class KnowledgeDocument
{
    public required Guid Id { get; set; }

    public required string Title { get; set; }

    public required string Source { get; set; }

    public required string ContentHash { get; set; }

    public string? ProcessingFingerprint { get; set; }

    public required DateTimeOffset CreatedAt { get; set; }

    public required DateTimeOffset UpdatedAt { get; set; }

    public ICollection<KnowledgeChunk> Chunks { get; } =
        new List<KnowledgeChunk>();
}
