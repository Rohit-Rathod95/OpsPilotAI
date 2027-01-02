namespace OpsPilot.AI.Knowledge;

public sealed record DocumentSection(
    string? Heading,
    int HeadingLevel,
    IReadOnlyList<string> HeadingHierarchy,
    string Content);
