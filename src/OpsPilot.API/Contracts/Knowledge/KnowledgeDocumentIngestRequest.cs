using System.ComponentModel.DataAnnotations;
using OpsPilot.AI.Knowledge;

namespace OpsPilot.API.Contracts.Knowledge;

/// <summary>Markdown content to validate, embed, and ingest.</summary>
public sealed record KnowledgeDocumentIngestRequest
{
    /// <summary>A stable relative source identifier.</summary>
    [Required, StringLength(500)]
    public required string Source { get; init; }

    /// <summary>Markdown content supplied directly in this request.</summary>
    [Required, StringLength(KnowledgeDocumentProcessingService.MaximumMarkdownBytes)]
    public required string Content { get; init; }
}
