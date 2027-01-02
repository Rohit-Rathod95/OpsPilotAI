using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using OpsPilot.AI.Knowledge;
using OpsPilot.API.Contracts.Knowledge;
using OpsPilot.API.Controllers;
using Xunit;

namespace OpsPilot.AI.Tests;

public sealed class KnowledgeDocumentProcessingTests
{
    private readonly MarkdownDocumentParser _parser = new();

    [Fact]
    public void Parser_preserves_heading_hierarchy_and_markdown_content()
    {
        var document = _parser.Parse(
            "runbooks/heading-test.md",
            """
            Introductory note.

            # PaymentService

            ## Database

            ### Connection failure

            - Check the endpoint.
            - Review the sanitized logs.

            | Signal | Meaning |
            | --- | --- |
            | 503 | Unavailable |
            """);

        var leaf = Assert.Single(
            document.Sections,
            section => section.Heading == "Connection failure");

        Assert.Equal("PaymentService", document.Title);
        Assert.Equal(
            new[] { "PaymentService", "Database", "Connection failure" },
            leaf.HeadingHierarchy);
        Assert.Contains("- Check the endpoint.", leaf.Content);
        Assert.Contains("| 503 | Unavailable |", leaf.Content);
        Assert.Contains(
            document.Sections,
            section => section.Heading is null &&
                section.Content == "Introductory note.");
    }

    [Fact]
    public void Parser_uses_filename_fallback_and_rejects_empty_content()
    {
        var document = _parser.Parse(
            "runbooks/database_connection-failure.md",
            "No heading here.");

        Assert.Equal("database connection failure", document.Title);
        Assert.Throws<InvalidKnowledgeDocumentException>(
            () => _parser.Parse("runbooks/empty.md", " \r\n\t"));
    }

    [Fact]
    public void Parser_normalizes_line_endings_and_hashes_normalized_utf8()
    {
        var lf = _parser.Parse(
            "runbooks/hash.md",
            "# Hash\n\nText.\n");
        var crlf = _parser.Parse(
            "runbooks/hash.md",
            "# Hash\r\n\r\nText.\r\n");
        var changed = _parser.Parse(
            "runbooks/hash.md",
            "# Hash\n\nChanged.\n");

        Assert.Equal(lf.NormalizedMarkdownContent, crlf.NormalizedMarkdownContent);
        Assert.Equal(lf.ContentHash, crlf.ContentHash);
        Assert.Equal(lf.ContentHash, lf.ContentHash.ToLowerInvariant());
        Assert.NotEqual(lf.ContentHash, changed.ContentHash);
    }

    [Fact]
    public void Parser_ignores_heading_like_lines_inside_fenced_code()
    {
        var document = _parser.Parse(
            "runbooks/fence.md",
            """
            ```markdown
            # Not a title
            ## Not a section
            ```

            # Actual title

            ```text
            ### Still code
            ```

            ## Actual section
            Body.
            """);

        Assert.Equal("Actual title", document.Title);
        Assert.Equal(
            new[] { "Actual title", "Actual section" },
            Assert.Single(
                document.Sections,
                section => section.Heading == "Actual section")
                .HeadingHierarchy);
        Assert.DoesNotContain(
            document.Sections,
            section => section.Heading == "Not a title");
    }

    [Fact]
    public void Parser_normalizes_relative_sources_and_rejects_absolute_or_traversal_paths()
    {
        Assert.Equal(
            "runbooks/database-failure.md",
            DocumentSourceIdentifier.Normalize(
                @"runbooks\database-failure.md"));

        Assert.Throws<InvalidKnowledgeDocumentException>(
            () => _parser.Parse("/etc/passwd", "# Secret"));
        Assert.Throws<InvalidKnowledgeDocumentException>(
            () => _parser.Parse(@"C:\private\file.md", "# Secret"));
        Assert.Throws<InvalidKnowledgeDocumentException>(
            () => _parser.Parse("runbooks/../private.md", "# Secret"));
        Assert.Throws<InvalidKnowledgeDocumentException>(
            () => _parser.Parse(@"runbooks\..\private.md", "# Secret"));
    }

    [Fact]
    public void Parser_preserves_unicode_document_text()
    {
        const string markdown = "# 支付服务 🛠️\n\n连接失败：数据库不可用。";

        var document = _parser.Parse("runbooks/unicode.md", markdown);

        Assert.Equal("支付服务 🛠️", document.Title);
        Assert.Contains("数据库不可用", document.NormalizedMarkdownContent);
        Assert.Matches("^[0-9a-f]{64}$", document.ContentHash);
    }

    [Fact]
    public void Chunker_keeps_short_coherent_section_in_one_contextual_chunk()
    {
        var document = _parser.Parse(
            "runbooks/short.md",
            "# PaymentService\n\n## Symptoms\n\nA brief failure description.");
        var chunker = CreateChunker();

        var chunk = Assert.Single(chunker.Chunk(document));

        Assert.Equal(0, chunk.ChunkIndex);
        Assert.Equal(
            new[] { "PaymentService", "Symptoms" },
            chunk.HeadingHierarchy);
        Assert.Contains("# PaymentService", chunk.Content);
        Assert.Contains("Section: Symptoms", chunk.Content);
        Assert.Contains("A brief failure description.", chunk.Content);
        Assert.Equal(
            ApproximateTokenEstimator.Estimate(chunk.Content),
            chunk.EstimatedTokenCount);
    }

    [Fact]
    public void Chunker_splits_oversized_sections_and_paragraphs_with_bounded_overlap()
    {
        var paragraph = string.Join(
            ' ',
            Enumerable.Range(0, 240)
                .Select(index => $"signal{index} explains the observed symptom."));
        var document = _parser.Parse(
            "runbooks/oversized.md",
            $"# PaymentService\n\n## Diagnostics\n\n{paragraph}");
        var options = new KnowledgeChunkingOptions
        {
            TargetTokens = 50,
            OverlapTokens = 8,
            MaxChunkTokens = 70
        };
        var chunker = new MarkdownDocumentChunker(options);

        var chunks = chunker.Chunk(document);

        Assert.True(chunks.Count > 2);
        Assert.All(
            chunks,
            chunk =>
            {
                Assert.False(string.IsNullOrWhiteSpace(chunk.Content));
                Assert.True(chunk.EstimatedTokenCount <= options.MaxChunkTokens);
                Assert.Equal(
                    ApproximateTokenEstimator.Estimate(chunk.Content),
                    chunk.EstimatedTokenCount);
                Assert.Contains("# PaymentService", chunk.Content);
                Assert.Contains("Section: Diagnostics", chunk.Content);
            });
        Assert.Equal(
            Enumerable.Range(0, chunks.Count),
            chunks.Select(chunk => chunk.ChunkIndex));

        var firstBody = chunks[0].Content.Split("\n\n").Last();
        var secondBody = chunks[1].Content.Split("\n\n").Last();
        var sharedTail = string.Join(
            ' ',
            firstBody.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .TakeLast(2));
        Assert.NotEmpty(sharedTail);
        Assert.Contains(sharedTail, secondBody, StringComparison.Ordinal);
    }

    [Fact]
    public void Chunker_splits_oversized_fenced_code_without_losing_fences()
    {
        var code = string.Join(
            '\n',
            Enumerable.Range(0, 160)
                .Select(index => $"var diagnosticValue{index} = {index};"));
        var document = _parser.Parse(
            "runbooks/code.md",
            $"# Diagnostics\n\n## Example\n\n```csharp\n{code}\n```");
        var options = new KnowledgeChunkingOptions
        {
            TargetTokens = 50,
            OverlapTokens = 5,
            MaxChunkTokens = 70
        };
        var chunks = new MarkdownDocumentChunker(options).Chunk(document);

        Assert.True(chunks.Count > 1);
        Assert.All(chunks, chunk =>
        {
            Assert.True(chunk.EstimatedTokenCount <= options.MaxChunkTokens);
            Assert.Contains("```csharp", chunk.Content);
            Assert.Contains("\n```", chunk.Content);
        });
    }

    [Fact]
    public void Chunker_makes_progress_with_long_unicode_text_and_is_deterministic()
    {
        var document = _parser.Parse(
            "runbooks/unicode-large.md",
            "# 支付故障\n\n## 证据\n\n" + new string('界', 4000));
        var chunker = new MarkdownDocumentChunker(
            new KnowledgeChunkingOptions
            {
                TargetTokens = 50,
                OverlapTokens = 0,
                MaxChunkTokens = 70
            });

        var first = chunker.Chunk(document);
        var second = chunker.Chunk(document);

        Assert.True(first.Count > 1);
        Assert.Equal(
            Enumerable.Range(0, first.Count),
            first.Select(chunk => chunk.ChunkIndex));
        Assert.All(first, chunk =>
        {
            Assert.False(string.IsNullOrWhiteSpace(chunk.Content));
            Assert.True(chunk.EstimatedTokenCount <= 70);
        });
        Assert.Equal(
            first.Select(chunk => chunk.Content),
            second.Select(chunk => chunk.Content));
    }

    [Theory]
    [InlineData(0, 0, 600)]
    [InlineData(400, -1, 600)]
    [InlineData(400, 400, 600)]
    [InlineData(400, 50, 399)]
    public void Chunking_options_reject_invalid_values(
        int target,
        int overlap,
        int maximum)
    {
        var options = new KnowledgeChunkingOptions
        {
            TargetTokens = target,
            OverlapTokens = overlap,
            MaxChunkTokens = maximum
        };

        Assert.Throws<ArgumentOutOfRangeException>(options.Validate);
    }

    [Fact]
    public void Processing_service_enforces_utf8_byte_limit()
    {
        var service = CreateProcessingService();
        var oversizedContent = new string(
            'x',
            KnowledgeDocumentProcessingService.MaximumMarkdownBytes + 1);

        var exception = Assert.Throws<InvalidKnowledgeDocumentException>(
            () => service.Process("runbooks/large.md", oversizedContent));

        Assert.Equal(413, exception.StatusCode);
    }

    [Fact]
    public void Preview_endpoint_is_hidden_outside_development()
    {
        var controller = new KnowledgeDocumentsController(
            new TestWebHostEnvironment("Production"),
            CreateProcessingService());

        var result = controller.Preview(
            new DocumentPreviewRequest
            {
                Source = "runbooks/preview.md",
                Content = "# Preview"
            },
            CancellationToken.None);

        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public void Processing_registration_does_not_require_database_configuration()
    {
        var configuration = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        services.AddOpsPilotKnowledgeProcessing(configuration);

        using var provider = services.BuildServiceProvider();
        var service = provider.GetRequiredService<
            KnowledgeDocumentProcessingService>();
        var result = service.Process(
            "runbooks/preview.md",
            "# Preview\n\n## Purpose\n\nNo database needed.");

        Assert.Equal("Preview", result.Document.Title);
        Assert.Single(result.Chunks);
    }

    private static MarkdownDocumentChunker CreateChunker()
    {
        return new MarkdownDocumentChunker(new KnowledgeChunkingOptions());
    }

    private static KnowledgeDocumentProcessingService CreateProcessingService()
    {
        var options = new KnowledgeChunkingOptions();
        return new KnowledgeDocumentProcessingService(
            new MarkdownDocumentParser(),
            new MarkdownDocumentChunker(options));
    }

    private sealed class TestWebHostEnvironment(string environmentName)
        : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "OpsPilot.AI.Tests";

        public IFileProvider WebRootFileProvider { get; set; } =
            new NullFileProvider();

        public string WebRootPath { get; set; } = string.Empty;

        public string EnvironmentName { get; set; } = environmentName;

        public string ContentRootPath { get; set; } = string.Empty;

        public IFileProvider ContentRootFileProvider { get; set; } =
            new NullFileProvider();
    }
}
