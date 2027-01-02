namespace OpsPilot.AI.Knowledge;

internal readonly record struct MarkdownFence(
    char Marker,
    int Length);

internal static class MarkdownFenceSyntax
{
    public static bool TryGetOpeningFence(
        string line,
        out MarkdownFence fence)
    {
        fence = default;

        var index = CountIndent(line);
        if (index > 3 || index >= line.Length ||
            line[index] is not ('`' or '~'))
        {
            return false;
        }

        var marker = line[index];
        var end = index;
        while (end < line.Length && line[end] == marker)
        {
            end++;
        }

        var length = end - index;
        if (length < 3 ||
            (marker == '`' &&
             line.AsSpan(end).Contains('`')))
        {
            return false;
        }

        fence = new MarkdownFence(marker, length);
        return true;
    }

    public static bool IsClosingFence(
        string line,
        MarkdownFence fence)
    {
        var index = CountIndent(line);
        if (index > 3 || index >= line.Length ||
            line[index] != fence.Marker)
        {
            return false;
        }

        var end = index;
        while (end < line.Length && line[end] == fence.Marker)
        {
            end++;
        }

        return end - index >= fence.Length &&
            string.IsNullOrWhiteSpace(line[end..]);
    }

    private static int CountIndent(string line)
    {
        var index = 0;
        while (index < line.Length && line[index] == ' ')
        {
            index++;
        }

        return index;
    }
}
