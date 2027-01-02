using System.Text;

namespace OpsPilot.AI.Knowledge;

public sealed class MarkdownDocumentChunker
{
    private readonly KnowledgeChunkingOptions _options;

    public MarkdownDocumentChunker(KnowledgeChunkingOptions options)
    {
        options.Validate();
        _options = options;
    }

    public IReadOnlyList<DocumentChunk> Chunk(
        ParsedKnowledgeDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var chunks = new List<DocumentChunk>();
        var chunkIndex = 0;

        foreach (var section in document.Sections)
        {
            if (string.IsNullOrWhiteSpace(section.Content))
            {
                continue;
            }

            var prefix = CreateHeadingPrefix(document, section);
            var prefixTokens = ApproximateTokenEstimator.Estimate(prefix);
            var maxBodyTokens = Math.Max(
                1,
                _options.MaxChunkTokens - prefixTokens);

            if (ApproximateTokenEstimator.Estimate(
                    prefix + section.Content) <= _options.MaxChunkTokens)
            {
                AddChunk(section.Content);
                continue;
            }

            var targetBodyTokens = Math.Max(
                1,
                Math.Min(
                    maxBodyTokens,
                    _options.TargetTokens - prefixTokens));
            var pieces = SplitSection(section.Content, targetBodyTokens);
            string? currentBody = null;
            var currentBlockId = -1;
            var currentAllowsOverlap = false;

            foreach (var piece in pieces)
            {
                if (currentBody is null)
                {
                    currentBody = piece.Text;
                    currentBlockId = piece.BlockId;
                    currentAllowsOverlap = piece.AllowsOverlap;
                    continue;
                }

                var joined = currentBody + "\n\n" + piece.Text;
                if (ApproximateTokenEstimator.Estimate(joined) <=
                    targetBodyTokens)
                {
                    currentBody = joined;
                    currentBlockId = piece.BlockId;
                    currentAllowsOverlap = piece.AllowsOverlap;
                    continue;
                }

                AddChunk(currentBody);

                var overlap = piece.AllowsOverlap &&
                    piece.IsContinuation &&
                    currentAllowsOverlap &&
                    currentBlockId == piece.BlockId
                        ? ApproximateTokenEstimator.TakeSuffixAtTokenBoundary(
                            currentBody,
                            _options.OverlapTokens)
                        : string.Empty;

                while (overlap.Length > 0 &&
                       ApproximateTokenEstimator.Estimate(
                           overlap + piece.Text) > maxBodyTokens)
                {
                    var overlapTokens =
                        ApproximateTokenEstimator.Estimate(overlap);
                    overlap = overlapTokens <= 1
                        ? string.Empty
                        : ApproximateTokenEstimator.TakeSuffixAtTokenBoundary(
                            overlap,
                            overlapTokens - 1);
                }

                currentBody = overlap + piece.Text;
                currentBlockId = piece.BlockId;
                currentAllowsOverlap = piece.AllowsOverlap;
            }

            if (!string.IsNullOrWhiteSpace(currentBody))
            {
                AddChunk(currentBody);
            }

            void AddChunk(string body)
            {
                var content = prefix + body;
                var estimatedTokens =
                    ApproximateTokenEstimator.Estimate(content);
                if (estimatedTokens > _options.MaxChunkTokens)
                {
                    throw new InvalidOperationException(
                        "Chunking exceeded the configured maximum token estimate.");
                }

                if (string.IsNullOrWhiteSpace(body))
                {
                    return;
                }

                chunks.Add(new DocumentChunk(
                    document.SourceIdentifier,
                    document.Title,
                    section.HeadingHierarchy.ToArray(),
                    chunkIndex++,
                    content,
                    estimatedTokens));
            }
        }

        return chunks;
    }

    private string CreateHeadingPrefix(
        ParsedKnowledgeDocument document,
        DocumentSection section)
    {
        var hierarchy = section.HeadingHierarchy.ToList();
        if (hierarchy.Count > 0 &&
            string.Equals(
                hierarchy[0],
                document.Title,
                StringComparison.Ordinal))
        {
            hierarchy.RemoveAt(0);
        }

        var prefixBudget = _options.MaxChunkTokens - 1;
        if (prefixBudget <= 0)
        {
            return string.Empty;
        }

        while (hierarchy.Count > 1 &&
               ApproximateTokenEstimator.Estimate(
                   FormatPrefix(document.Title, hierarchy)) > prefixBudget)
        {
            hierarchy.RemoveAt(0);
        }

        var prefix = FormatPrefix(document.Title, hierarchy);
        if (ApproximateTokenEstimator.Estimate(prefix) <= prefixBudget)
        {
            return prefix;
        }

        var leaf = hierarchy.Count == 0
            ? []
            : new[] { hierarchy[^1] };
        var sectionLine = leaf.Length == 0
            ? string.Empty
            : "\n\nSection: " + leaf[0];
        var fixedPrefix = "# \n" + sectionLine + "\n\n";
        var titleBudget = Math.Max(
            0,
            prefixBudget -
            ApproximateTokenEstimator.Estimate(fixedPrefix));
        var truncatedTitle = titleBudget == 0
            ? string.Empty
            : ApproximateTokenEstimator.SplitAtTokenBoundaries(
                    document.Title,
                    titleBudget)
                .FirstOrDefault()
                ?? string.Empty;
        prefix = FormatPrefix(truncatedTitle, leaf);

        return ApproximateTokenEstimator.Estimate(prefix) <= prefixBudget
            ? prefix
            : ApproximateTokenEstimator.SplitAtTokenBoundaries(
                    prefix,
                    prefixBudget)
                .FirstOrDefault()
                ?? string.Empty;
    }

    private IReadOnlyList<ChunkPiece> SplitSection(
        string content,
        int tokenBudget)
    {
        var pieces = new List<ChunkPiece>();
        var blocks = SplitIntoMarkdownBlocks(content);
        var blockId = 0;

        foreach (var block in blocks)
        {
            var blockPieces = SplitBlock(block, tokenBudget);
            var allowsOverlap = blockPieces.Count > 1 &&
                !IsCompleteFencedCodeBlock(block, out _, out _, out _);

            for (var index = 0; index < blockPieces.Count; index++)
            {
                pieces.Add(new ChunkPiece(
                    blockPieces[index],
                    blockId,
                    IsContinuation: index > 0,
                    AllowsOverlap: allowsOverlap));
            }

            blockId++;
        }

        return pieces;
    }

    private static IReadOnlyList<string> SplitBlock(
        string block,
        int tokenBudget)
    {
        if (ApproximateTokenEstimator.Estimate(block) <= tokenBudget)
        {
            return [block];
        }

        if (IsCompleteFencedCodeBlock(
                block,
                out var openingLine,
                out var closingLine,
                out var code))
        {
            var wrapperTokens = ApproximateTokenEstimator.Estimate(
                openingLine + "\n" + closingLine);
            var innerBudget = tokenBudget - wrapperTokens;
            if (innerBudget > 0)
            {
                var codePieces =
                    ApproximateTokenEstimator.SplitAtTokenBoundaries(
                        code,
                        innerBudget);
                var wrapped = codePieces
                    .Select(piece =>
                        openingLine + "\n" + piece + "\n" + closingLine)
                    .ToArray();

                if (wrapped.All(piece =>
                        ApproximateTokenEstimator.Estimate(piece) <= tokenBudget))
                {
                    return wrapped;
                }
            }
        }

        return ApproximateTokenEstimator.SplitAtTokenBoundaries(
            block,
            tokenBudget);
    }

    private static IReadOnlyList<string> SplitIntoMarkdownBlocks(
        string content)
    {
        var blocks = new List<string>();
        var current = new StringBuilder();
        var insideFence = false;
        var activeFence = default(MarkdownFence);

        foreach (var line in content.Split('\n'))
        {
            if (!insideFence && string.IsNullOrWhiteSpace(line))
            {
                AddCurrentBlock();
                continue;
            }

            if (current.Length > 0)
            {
                current.Append('\n');
            }

            current.Append(line);

            if (insideFence)
            {
                if (MarkdownFenceSyntax.IsClosingFence(line, activeFence))
                {
                    insideFence = false;
                }
            }
            else if (MarkdownFenceSyntax.TryGetOpeningFence(
                         line,
                         out activeFence))
            {
                insideFence = true;
            }
        }

        AddCurrentBlock();
        return blocks;

        void AddCurrentBlock()
        {
            if (current.Length > 0)
            {
                blocks.Add(current.ToString());
                current.Clear();
            }
        }
    }

    private static bool IsCompleteFencedCodeBlock(
        string block,
        out string openingLine,
        out string closingLine,
        out string code)
    {
        openingLine = string.Empty;
        closingLine = string.Empty;
        code = string.Empty;

        var lines = block.Split('\n');
        if (lines.Length < 2 ||
            !MarkdownFenceSyntax.TryGetOpeningFence(
                lines[0],
                out var fence) ||
            !MarkdownFenceSyntax.IsClosingFence(lines[^1], fence))
        {
            return false;
        }

        openingLine = lines[0];
        closingLine = lines[^1];
        code = string.Join('\n', lines.Skip(1).SkipLast(1));
        return true;
    }

    private static string FormatPrefix(
        string title,
        IReadOnlyList<string> hierarchy)
    {
        var prefix = new StringBuilder()
            .Append("# ")
            .Append(title);

        if (hierarchy.Count > 0)
        {
            prefix.Append("\n\nSection: ")
                .Append(string.Join(" > ", hierarchy));
        }

        return prefix.Append("\n\n").ToString();
    }

    private sealed record ChunkPiece(
        string Text,
        int BlockId,
        bool IsContinuation,
        bool AllowsOverlap);
}
