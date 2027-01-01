using Microsoft.AspNetCore.Mvc;
using OpsPilot.AI.Embeddings;
using OpsPilot.API.Contracts.AI;

namespace OpsPilot.API.Controllers;

[ApiController]
[Route("api/ai/embeddings")]
public sealed class EmbeddingsController : ControllerBase
{
    private readonly EmbeddingService _embeddingService;
    private readonly IWebHostEnvironment _environment;

    public EmbeddingsController(
        EmbeddingService embeddingService,
        IWebHostEnvironment environment)
    {
        _embeddingService = embeddingService;
        _environment = environment;
    }

    [HttpPost("generate")]
    public async Task<IActionResult> Generate(
        [FromBody] EmbeddingGenerateRequest request,
        CancellationToken cancellationToken)
    {
        if (!_environment.IsDevelopment())
        {
            return NotFound();
        }

        var inputType = request.InputType?.ToLowerInvariant() switch
        {
            "document" => EmbeddingInputType.Document,
            "query" => EmbeddingInputType.Query,
            _ => (EmbeddingInputType?)null
        };
        if (inputType is null)
        {
            return BadRequest(
                "InputType must be either 'document' or 'query'.");
        }

        var result = await _embeddingService.GenerateAsync(
            request.Texts,
            inputType.Value,
            cancellationToken);

        return Ok(new
        {
            result.Model,
            result.Dimensions,
            EmbeddingCount = result.Embeddings.Count,
            Usage = new { result.TotalTokens },
            result.Embeddings
        });
    }

    [HttpPost("similarity")]
    public async Task<IActionResult> Similarity(
        [FromBody] EmbeddingSimilarityRequest request,
        CancellationToken cancellationToken)
    {
        if (!_environment.IsDevelopment())
        {
            return NotFound();
        }

        var (query, documents) =
            await _embeddingService.GenerateSimilarityInputsAsync(
                request.Query,
                request.Documents,
                cancellationToken);

        var queryVector = query.Embeddings[0];
        var ranked = documents.Embeddings
            .Select((vector, index) => new
            {
                Index = index,
                Text = request.Documents[index],
                Similarity = VectorSimilarity.CosineSimilarity(
                    queryVector,
                    vector)
            })
            .OrderByDescending(item => item.Similarity)
            .ThenBy(item => item.Index)
            .Select(item => new
            {
                item.Text,
                item.Similarity
            })
            .ToList();

        return Ok(new
        {
            Model = query.Model,
            Dimensions = query.Dimensions,
            Documents = ranked
        });
    }
}
