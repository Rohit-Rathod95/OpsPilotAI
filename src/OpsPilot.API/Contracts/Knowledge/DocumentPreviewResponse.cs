namespace OpsPilot.API.Contracts.Knowledge;

/// <summary>Summary of parsed Markdown and its deterministic preview chunks.</summary>
public sealed record DocumentPreviewResponse(
    string Title,
    string Source,
    string ContentHash,
    int SectionCount,
    int ChunkCount,
    IReadOnlyList<DocumentPreviewChunkResponse> Chunks);

/// <summary>A chunk and its source heading context.</summary>
public sealed record DocumentPreviewChunkResponse(
    int Index,
    IReadOnlyList<string> HeadingHierarchy,
    int EstimatedTokenCount,
    string Content);
