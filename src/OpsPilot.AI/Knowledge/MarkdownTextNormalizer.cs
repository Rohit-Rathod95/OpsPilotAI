namespace OpsPilot.AI.Knowledge;

public static class MarkdownTextNormalizer
{
    public static string Normalize(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);

        var normalized = markdown.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n');

        return normalized.StartsWith('\uFEFF')
            ? normalized[1..]
            : normalized;
    }
}
