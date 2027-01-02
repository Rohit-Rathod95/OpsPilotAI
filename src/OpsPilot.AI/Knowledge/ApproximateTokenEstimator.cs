using System.Text;

namespace OpsPilot.AI.Knowledge;

public static class ApproximateTokenEstimator
{
    public static int Estimate(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        var unicodeScalarCount = 0;
        foreach (var _ in text.EnumerateRunes())
        {
            unicodeScalarCount++;
        }

        return (unicodeScalarCount + 3) / 4;
    }

    internal static IReadOnlyList<string> SplitAtTokenBoundaries(
        string text,
        int tokenBudget)
    {
        if (tokenBudget <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(tokenBudget));
        }

        var maxRunes = (long)tokenBudget * 4;
        var result = new List<string>();
        var offset = 0;

        while (offset < text.Length)
        {
            var remaining = text[offset..];
            var hardEnd = GetHardEnd(remaining, maxRunes);
            if (hardEnd == remaining.Length)
            {
                result.Add(remaining);
                break;
            }

            var boundary = FindPreferredBoundary(remaining, hardEnd);
            if (boundary <= 0)
            {
                boundary = hardEnd;
            }

            result.Add(remaining[..boundary]);
            offset += boundary;
        }

        return result;
    }

    internal static string TakeSuffixAtTokenBoundary(
        string text,
        int tokenBudget)
    {
        if (tokenBudget <= 0 || text.Length == 0)
        {
            return string.Empty;
        }

        var maxRunes = (long)tokenBudget * 4;
        var runeCount = 0L;
        var start = text.Length;
        while (start > 0 && runeCount < maxRunes)
        {
            var status = Rune.DecodeLastFromUtf16(
                text.AsSpan(0, start),
                out _,
                out var consumed);
            if (status != System.Buffers.OperationStatus.Done)
            {
                start--;
            }
            else
            {
                start -= consumed;
            }

            runeCount++;
        }

        if (start == 0)
        {
            return text;
        }

        var preferredStart = FindSuffixBoundary(text, start);
        return text[preferredStart..];
    }

    private static int GetHardEnd(string text, long maxRunes)
    {
        var runeCount = 0L;
        var offset = 0;

        foreach (var rune in text.EnumerateRunes())
        {
            if (runeCount == maxRunes)
            {
                break;
            }

            offset += rune.Utf16SequenceLength;
            runeCount++;
        }

        return offset;
    }

    private static int FindPreferredBoundary(string text, int hardEnd)
    {
        var lowerBound = hardEnd / 2;
        var paragraph = text.LastIndexOf(
            "\n\n",
            hardEnd - 1,
            hardEnd,
            StringComparison.Ordinal);
        if (paragraph >= lowerBound)
        {
            return paragraph + 2;
        }

        for (var index = hardEnd - 2; index >= lowerBound; index--)
        {
            if (text[index] is '.' or '!' or '?' &&
                char.IsWhiteSpace(text[index + 1]))
            {
                return index + 2;
            }
        }

        var newline = text.LastIndexOf('\n', hardEnd - 1, hardEnd);
        if (newline >= lowerBound)
        {
            return newline + 1;
        }

        for (var index = hardEnd - 1; index >= lowerBound; index--)
        {
            if (char.IsWhiteSpace(text[index]))
            {
                return index + 1;
            }
        }

        return hardEnd;
    }

    private static int FindSuffixBoundary(string text, int start)
    {
        for (var index = start; index < text.Length; index++)
        {
            if (char.IsWhiteSpace(text[index]))
            {
                return index;
            }
        }

        return start;
    }
}
