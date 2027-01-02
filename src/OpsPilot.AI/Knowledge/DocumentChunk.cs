namespace OpsPilot.AI.Knowledge;

public sealed record DocumentChunk(
    string SourceIdentifier,
    string DocumentTitle,
    IReadOnlyList<string> HeadingHierarchy,
    int ChunkIndex,
    string Content,
    int EstimatedTokenCount);
