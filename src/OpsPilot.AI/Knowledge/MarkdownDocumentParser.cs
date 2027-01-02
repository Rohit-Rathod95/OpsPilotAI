using System.Security.Cryptography;
using System.Text;

namespace OpsPilot.AI.Knowledge;

public sealed class MarkdownDocumentParser
{
    public ParsedKnowledgeDocument Parse(
        string sourceIdentifier,
        string markdown)
    {
        var source = DocumentSourceIdentifier.Normalize(sourceIdentifier);
        var normalized = MarkdownTextNormalizer.Normalize(markdown);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            throw new InvalidKnowledgeDocumentException(
                "Markdown content cannot be empty or whitespace-only.");
        }

        var (sections, firstH1) = ParseSections(normalized);
        var title = firstH1 ?? GetFilenameTitle(source);
        var hash = Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))
            .ToLowerInvariant();

        return new ParsedKnowledgeDocument(
            title,
            source,
            normalized,
            hash,
            sections);
    }

    private static (IReadOnlyList<DocumentSection> Sections, string? FirstH1)
        ParseSections(string markdown)
    {
        var lines = markdown.Split('\n');
        var sections = new List<DocumentSection>();
        var headingStack = new List<(int Level, string Text)>();
        var sectionLines = new List<string>();
        string? currentHeading = null;
        var currentLevel = 0;
        IReadOnlyList<string> currentHierarchy = [];
        var hasCurrentHeading = false;
        string? firstH1 = null;
        var inFence = false;
        var activeFence = default(MarkdownFence);

        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];

            if (inFence)
            {
                sectionLines.Add(line);
                if (MarkdownFenceSyntax.IsClosingFence(line, activeFence))
                {
                    inFence = false;
                }

                continue;
            }

            if (MarkdownFenceSyntax.TryGetOpeningFence(line, out activeFence))
            {
                inFence = true;
                sectionLines.Add(line);
                continue;
            }

            if (TryParseAtxHeading(line, out var heading, out var level))
            {
                AddHeading();
                continue;
            }

            if (index + 1 < lines.Length &&
                !string.IsNullOrWhiteSpace(line) &&
                TryParseSetextHeading(lines[index + 1], out level))
            {
                heading = line.Trim();
                index++;
                AddHeading();
                continue;
            }

            sectionLines.Add(line);

            void AddHeading()
            {
                if (hasCurrentHeading)
                {
                    AddSection(
                        sections,
                        currentHeading,
                        currentLevel,
                        currentHierarchy,
                        sectionLines);
                }
                else if (sectionLines.Any(
                             contentLine =>
                                 !string.IsNullOrWhiteSpace(contentLine)))
                {
                    AddSection(
                        sections,
                        null,
                        0,
                        [],
                        sectionLines);
                }

                sectionLines.Clear();

                while (headingStack.Count > 0 &&
                       headingStack[^1].Level >= level)
                {
                    headingStack.RemoveAt(headingStack.Count - 1);
                }

                headingStack.Add((level, heading));
                currentHeading = heading;
                currentLevel = level;
                currentHierarchy = headingStack
                    .Select(item => item.Text)
                    .ToArray();
                hasCurrentHeading = true;

                if (level == 1 && firstH1 is null)
                {
                    firstH1 = heading;
                }
            }
        }

        if (hasCurrentHeading)
        {
            AddSection(
                sections,
                currentHeading,
                currentLevel,
                currentHierarchy,
                sectionLines);
        }
        else if (sectionLines.Any(
                     contentLine =>
                         !string.IsNullOrWhiteSpace(contentLine)))
        {
            AddSection(sections, null, 0, [], sectionLines);
        }

        return (sections, firstH1);
    }

    private static void AddSection(
        ICollection<DocumentSection> sections,
        string? heading,
        int headingLevel,
        IReadOnlyList<string> headingHierarchy,
        IReadOnlyCollection<string> lines)
    {
        var content = string.Join('\n', lines);
        content = TrimBlankLines(content);

        sections.Add(new DocumentSection(
            heading,
            headingLevel,
            headingHierarchy.ToArray(),
            content));
    }

    private static string TrimBlankLines(string content)
    {
        var lines = content.Split('\n').ToList();
        while (lines.Count > 0 && string.IsNullOrWhiteSpace(lines[0]))
        {
            lines.RemoveAt(0);
        }

        while (lines.Count > 0 &&
               string.IsNullOrWhiteSpace(lines[^1]))
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return string.Join('\n', lines);
    }

    private static bool TryParseAtxHeading(
        string line,
        out string heading,
        out int level)
    {
        heading = string.Empty;
        level = 0;

        var indent = 0;
        while (indent < line.Length &&
               indent < 4 &&
               line[indent] == ' ')
        {
            indent++;
        }

        if (indent > 3 || indent >= line.Length ||
            line[indent] != '#')
        {
            return false;
        }

        var end = indent;
        while (end < line.Length && line[end] == '#')
        {
            end++;
        }

        level = end - indent;
        if (level is < 1 or > 6 ||
            (end < line.Length && !char.IsWhiteSpace(line[end])))
        {
            return false;
        }

        heading = RemoveClosingHashes(line[end..].Trim());
        return heading.Length > 0;
    }

    private static string RemoveClosingHashes(string heading)
    {
        var end = heading.Length;
        while (end > 0 && heading[end - 1] == '#')
        {
            end--;
        }

        if (end < heading.Length &&
            (end == 0 || char.IsWhiteSpace(heading[end - 1])))
        {
            return heading[..end].TrimEnd();
        }

        return heading;
    }

    private static bool TryParseSetextHeading(
        string line,
        out int level)
    {
        level = 0;

        var trimmed = line.Trim();
        if (trimmed.Length == 0)
        {
            return false;
        }

        var marker = trimmed[0];
        if (marker is not ('=' or '-'))
        {
            return false;
        }

        if (trimmed.Any(character => character != marker))
        {
            return false;
        }

        level = marker == '=' ? 1 : 2;
        return true;
    }

    private static string GetFilenameTitle(string sourceIdentifier)
    {
        var filename = sourceIdentifier[
            (sourceIdentifier.LastIndexOf('/') + 1)..];
        var extensionIndex = filename.LastIndexOf('.');
        if (extensionIndex > 0)
        {
            filename = filename[..extensionIndex];
        }

        var title = filename
            .Replace('-', ' ')
            .Replace('_', ' ')
            .Trim();

        return title.Length == 0 ? "Untitled document" : title;
    }
}
