namespace OpsPilot.AI.Knowledge;

public sealed record DocumentProcessingResult(
    ParsedKnowledgeDocument Document,
    IReadOnlyList<DocumentChunk> Chunks);
