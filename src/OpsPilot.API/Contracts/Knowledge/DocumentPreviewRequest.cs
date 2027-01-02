using System.ComponentModel.DataAnnotations;

namespace OpsPilot.API.Contracts.Knowledge;

/// <summary>Markdown content to process without reading a server-side file.</summary>
public sealed record DocumentPreviewRequest
{
    /// <summary>A stable relative source identifier, such as a runbook path.</summary>
    [Required, StringLength(500)]
    public required string Source { get; init; }

    /// <summary>Markdown text supplied directly in this request.</summary>
    [Required]
    public required string Content { get; init; }
}
