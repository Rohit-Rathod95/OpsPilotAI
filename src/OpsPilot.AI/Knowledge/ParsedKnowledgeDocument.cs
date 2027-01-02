namespace OpsPilot.AI.Knowledge;

public sealed record ParsedKnowledgeDocument(
    string Title,
    string SourceIdentifier,
    string NormalizedMarkdownContent,
    string ContentHash,
    IReadOnlyList<DocumentSection> Sections);
