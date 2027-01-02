using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using OpsPilot.AI.Knowledge;
using OpsPilot.API.Contracts.Knowledge;

namespace OpsPilot.API.Controllers;

[ApiController]
[Route("api/knowledge/documents")]
public sealed class KnowledgeDocumentIngestionController : ControllerBase
{
    private const int MaximumPageSize = 100;
    private const int MaximumPageNumber = 100_000;

    private readonly IWebHostEnvironment _environment;
    private readonly IServiceProvider _services;

    public KnowledgeDocumentIngestionController(
        IWebHostEnvironment environment,
        IServiceProvider services)
    {
        _environment = environment;
        _services = services;
    }

    /// <summary>Generate embeddings and persist a Markdown document.</summary>
    [HttpPost("ingest")]
    [Consumes("application/json")]
    [RequestSizeLimit(1_048_576)]
    [ProducesResponseType<KnowledgeDocumentIngestionResponse>(
        StatusCodes.Status200OK)]
    [ProducesResponseType<KnowledgeDocumentIngestionResponse>(
        StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(
        StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(
        StatusCodes.Status413PayloadTooLarge)]
    public async Task<IActionResult> Ingest(
        [FromBody] KnowledgeDocumentIngestRequest request,
        CancellationToken cancellationToken)
    {
        if (!_environment.IsDevelopment())
        {
            return NotFound();
        }

        var service = _services.GetRequiredService<
            IKnowledgeDocumentIngestionService>();
        var result = await service.IngestAsync(
                request.Source,
                request.Content,
                cancellationToken)
            .ConfigureAwait(false);
        var response = ToResponse(result);

        return result.Status == KnowledgeDocumentIngestionStatus.Created
            ? CreatedAtAction(
                nameof(GetById),
                new { id = result.DocumentId },
                response)
            : Ok(response);
    }

    /// <summary>List stored knowledge documents with bounded pagination.</summary>
    [HttpGet]
    [ProducesResponseType<KnowledgeDocumentListResponse>(
        StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(
        StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> List(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        if (!_environment.IsDevelopment())
        {
            return NotFound();
        }

        if (page is < 1 or > MaximumPageNumber ||
            pageSize is < 1 or > MaximumPageSize)
        {
            return Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Invalid document page",
                detail:
                    $"Page must be 1-{MaximumPageNumber} and pageSize must be 1-{MaximumPageSize}.");
        }

        var service = _services.GetRequiredService<
            IKnowledgeDocumentIngestionService>();
        var result = await service.ListAsync(
                page,
                pageSize,
                cancellationToken)
            .ConfigureAwait(false);

        return Ok(new KnowledgeDocumentListResponse(
            result.Page,
            result.PageSize,
            result.TotalCount,
            result.Items.Select(item =>
                    new KnowledgeDocumentListItemResponse(
                        item.Id,
                        item.Title,
                        item.Source,
                        item.ContentHash,
                        item.CreatedAt,
                        item.UpdatedAt,
                        item.ChunkCount))
                .ToArray()));
    }

    /// <summary>Get one stored document and vector-free chunk metadata.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<KnowledgeDocumentDetailsResponse>(
        StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(
        Guid id,
        CancellationToken cancellationToken)
    {
        if (!_environment.IsDevelopment())
        {
            return NotFound();
        }

        var service = _services.GetRequiredService<
            IKnowledgeDocumentIngestionService>();
        var document = await service.GetByIdAsync(id, cancellationToken)
            .ConfigureAwait(false);

        if (document is null)
        {
            return Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Knowledge document not found",
                detail: "No knowledge document with the specified id exists.");
        }

        return Ok(new KnowledgeDocumentDetailsResponse(
            document.Id,
            document.Title,
            document.Source,
            document.ContentHash,
            document.CreatedAt,
            document.UpdatedAt,
            document.Chunks.Count,
            document.Chunks.Select(chunk =>
                    new KnowledgeChunkMetadataResponse(
                        chunk.ChunkIndex,
                        chunk.EmbeddingModel,
                        chunk.EmbeddingDimensions,
                        chunk.ContentLength,
                        chunk.CreatedAt))
                .ToArray()));
    }

    private static KnowledgeDocumentIngestionResponse ToResponse(
        KnowledgeDocumentIngestionResult result) =>
        new(
            result.DocumentId,
            result.DocumentTitle,
            result.SourceIdentifier,
            result.ContentHash,
            result.Status.ToString(),
            result.ChunkCount,
            result.EmbeddingsGenerated,
            result.EmbeddingModel,
            result.EmbeddingDimensions,
            result.TotalTokens,
            result.DurationMilliseconds);
}
