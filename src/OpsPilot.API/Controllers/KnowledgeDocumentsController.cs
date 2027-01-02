using Microsoft.AspNetCore.Mvc;
using OpsPilot.AI.Knowledge;
using OpsPilot.API.Contracts.Knowledge;

namespace OpsPilot.API.Controllers;

[ApiController]
[Route("api/knowledge/documents")]
public sealed class KnowledgeDocumentsController : ControllerBase
{
    private const int MaximumRequestBytes = 1_048_576;

    private readonly IWebHostEnvironment _environment;
    private readonly KnowledgeDocumentProcessingService _processingService;

    public KnowledgeDocumentsController(
        IWebHostEnvironment environment,
        KnowledgeDocumentProcessingService processingService)
    {
        _environment = environment;
        _processingService = processingService;
    }

    [HttpPost("preview")]
    [Consumes("application/json")]
    [RequestSizeLimit(MaximumRequestBytes)]
    public IActionResult Preview(
        [FromBody] DocumentPreviewRequest request,
        CancellationToken cancellationToken)
    {
        if (!_environment.IsDevelopment())
        {
            return NotFound();
        }

        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            var result = _processingService.Process(
                request.Source,
                request.Content);

            var response = new DocumentPreviewResponse(
                result.Document.Title,
                result.Document.SourceIdentifier,
                result.Document.ContentHash,
                result.Document.Sections.Count,
                result.Chunks.Count,
                result.Chunks
                    .Select(chunk => new DocumentPreviewChunkResponse(
                        chunk.ChunkIndex,
                        chunk.HeadingHierarchy,
                        chunk.EstimatedTokenCount,
                        chunk.Content))
                    .ToArray());

            return Ok(response);
        }
        catch (InvalidKnowledgeDocumentException exception)
        {
            return Problem(
                statusCode: exception.StatusCode,
                title: "Invalid document preview request",
                detail: exception.Message);
        }
    }
}
