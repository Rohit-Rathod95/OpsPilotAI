using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace OpsPilot.AI.Embeddings;

public sealed class EmbeddingService
{
    private const int MaximumTextLength = 32_000;

    private readonly IEmbeddingGenerator<string, Embedding<float>> _generator;
    private readonly EmbeddingOptions _options;

    public EmbeddingService(
        IEmbeddingGenerator<string, Embedding<float>> generator,
        IOptions<EmbeddingOptions> options)
    {
        _generator = generator;
        _options = options.Value;
    }

    public string Model => GetModel();

    public int Dimensions => _options.Dimensions;

    public int MaxBatchSize => _options.MaxBatchSize;

    public Task<EmbeddingGenerationResult> GenerateQueryAsync(
        string query,
        CancellationToken cancellationToken = default) =>
        GenerateAsync([query], EmbeddingInputType.Query, cancellationToken);

    public Task<EmbeddingGenerationResult> GenerateDocumentsAsync(
        IEnumerable<string> documents,
        CancellationToken cancellationToken = default) =>
        GenerateAsync(documents, EmbeddingInputType.Document, cancellationToken);

    public async Task<(
        EmbeddingGenerationResult Query,
        EmbeddingGenerationResult Documents)> GenerateSimilarityInputsAsync(
        string query,
        IEnumerable<string> documents,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            throw new EmbeddingRequestException(
                "Query text cannot be empty.");
        }

        if (documents is null)
        {
            throw new EmbeddingRequestException(
                "At least one document is required.");
        }

        var documentArray = documents.ToArray();
        ValidateInputs([query], EmbeddingInputType.Query);
        ValidateInputs(documentArray, EmbeddingInputType.Document);

        var queryResult = await GenerateAsync(
            [query],
            EmbeddingInputType.Query,
            cancellationToken).ConfigureAwait(false);
        var documentResult = await GenerateAsync(
            documentArray,
            EmbeddingInputType.Document,
            cancellationToken).ConfigureAwait(false);

        return (queryResult, documentResult);
    }

    public async Task<EmbeddingGenerationResult> GenerateAsync(
        IEnumerable<string> texts,
        EmbeddingInputType inputType,
        CancellationToken cancellationToken = default)
    {
        if (texts is null)
        {
            throw new EmbeddingRequestException(
                "Text values are required.");
        }
        var inputs = texts.ToArray();
        ValidateInputs(inputs, inputType);

        var options = EmbeddingRequestOptions.Create(
            inputType,
            _options.Model,
            _options.Dimensions);

        var generated = await _generator.GenerateAsync(
            inputs,
            options,
            cancellationToken).ConfigureAwait(false);

        if (generated.Count != inputs.Length)
        {
            throw new InvalidOperationException(
                "The embedding generator did not return one vector per input.");
        }

        var vectors = new float[generated.Count][];
        for (var index = 0; index < generated.Count; index++)
        {
            var vector = generated[index].Vector;
            if (vector.Length != _options.Dimensions)
            {
                throw new InvalidOperationException(
                    "The embedding generator returned an invalid vector.");
            }

            foreach (var value in vector.Span)
            {
                if (!float.IsFinite(value))
                {
                    throw new InvalidOperationException(
                        "The embedding generator returned an invalid vector.");
                }
            }

            vectors[index] = vector.ToArray();
        }

        return new EmbeddingGenerationResult(
            GetModel(),
            _options.Dimensions,
            vectors,
            generated.Usage?.TotalTokenCount);
    }

    private string GetModel()
    {
        var metadata = _generator.GetService(
            typeof(EmbeddingGeneratorMetadata)) as EmbeddingGeneratorMetadata;

        return !string.IsNullOrWhiteSpace(metadata?.DefaultModelId)
            ? metadata.DefaultModelId
            : _options.Model;
    }

    private void ValidateInputs(
        string[] inputs,
        EmbeddingInputType inputType)
    {
        if (inputType is not (EmbeddingInputType.Document or EmbeddingInputType.Query))
        {
            throw new EmbeddingRequestException(
                "The embedding input type must be query or document.");
        }

        if (inputs.Length == 0)
        {
            throw new EmbeddingRequestException(
                "At least one text is required.");
        }

        if (inputs.Length > _options.MaxBatchSize)
        {
            throw new EmbeddingRequestException(
                $"The batch cannot contain more than {_options.MaxBatchSize} texts.");
        }

        if (inputs.Any(string.IsNullOrWhiteSpace))
        {
            throw new EmbeddingRequestException(
                "Text values cannot be empty.");
        }

        if (inputs.Any(text => text.Length > MaximumTextLength))
        {
            throw new EmbeddingRequestException(
                $"Each text must contain no more than {MaximumTextLength} characters.");
        }
    }
}

public sealed record EmbeddingGenerationResult(
    string Model,
    int Dimensions,
    IReadOnlyList<float[]> Embeddings,
    long? TotalTokens);
