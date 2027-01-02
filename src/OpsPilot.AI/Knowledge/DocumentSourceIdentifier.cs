namespace OpsPilot.AI.Knowledge;

public static class DocumentSourceIdentifier
{
    public const int MaximumLength = 500;

    public static string Normalize(string sourceIdentifier)
    {
        if (string.IsNullOrWhiteSpace(sourceIdentifier) ||
            sourceIdentifier.Length > MaximumLength)
        {
            throw new InvalidKnowledgeDocumentException(
                "Source must be a non-empty relative identifier of at most 500 characters.");
        }

        var normalized = sourceIdentifier.Replace('\\', '/');

        if (normalized[0] == '/' ||
            normalized.StartsWith("//", StringComparison.Ordinal) ||
            (normalized.Length >= 2 &&
             char.IsAsciiLetter(normalized[0]) &&
             normalized[1] == ':'))
        {
            throw new InvalidKnowledgeDocumentException(
                "Source must be relative and cannot be an absolute path.");
        }

        var segments = normalized.Split('/');
        if (segments.Any(segment =>
                segment.Length == 0 ||
                segment is "." or ".." ||
                segment.Trim() != segment ||
                segment.Contains(':') ||
                segment.Any(char.IsControl)))
        {
            throw new InvalidKnowledgeDocumentException(
                "Source contains an invalid or traversal path segment.");
        }

        return normalized;
    }
}
