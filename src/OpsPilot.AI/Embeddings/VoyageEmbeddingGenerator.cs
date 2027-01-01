using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace OpsPilot.AI.Embeddings;

public sealed class VoyageEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
{
    private const int MaximumTextLength = 32_000;

    private readonly HttpClient _httpClient;
    private readonly EmbeddingOptions _options;
    private readonly EmbeddingGeneratorMetadata _metadata;

    public VoyageEmbeddingGenerator(
        HttpClient httpClient,
        IOptions<EmbeddingOptions> options)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _options.Validate();
        _metadata = new EmbeddingGeneratorMetadata(
            "Voyage",
            new Uri(_options.BaseUrl),
            _options.Model,
            _options.Dimensions);
    }

    public async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(values);
        cancellationToken.ThrowIfCancellationRequested();

        var inputs = values.ToArray();
        ValidateInputs(inputs);

        var apiKey = _options.ApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new EmbeddingProviderException(
                EmbeddingProviderError.MissingCredentials,
                "Voyage embedding credentials are not configured.");
        }

        var model = options?.ModelId ?? _options.Model;
        var dimensions = options?.Dimensions ?? _options.Dimensions;
        if (string.IsNullOrWhiteSpace(model)
            || model.Length > 128
            || dimensions is not (256 or 512 or 1024 or 2048))
        {
            throw new EmbeddingRequestException(
                "The requested embedding model or dimensions are invalid.");
        }

        var requestBody = new VoyageEmbeddingRequest(
            inputs,
            model,
            dimensions,
            EmbeddingRequestOptions.GetProviderInputType(options));

        using var timeoutSource =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(TimeSpan.FromSeconds(_options.TimeoutSeconds));

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            "embeddings")
        {
            Content = JsonContent.Create(requestBody)
        };
        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", apiKey.Trim());

        try
        {
            using var response = await _httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseContentRead,
                timeoutSource.Token).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                throw CreateStatusException(response.StatusCode);
            }

            await using var responseStream =
                await response.Content.ReadAsStreamAsync(timeoutSource.Token)
                    .ConfigureAwait(false);

            var parsed = await ParseResponseAsync(
                responseStream,
                inputs.Length,
                model,
                dimensions,
                timeoutSource.Token).ConfigureAwait(false);

            var generated = new GeneratedEmbeddings<Embedding<float>>(
                parsed.Vectors.Select(vector =>
                    new Embedding<float>(vector)));
            generated.Usage = parsed.TotalTokens is null
                ? null
                : new UsageDetails
                {
                    InputTokenCount = parsed.TotalTokens,
                    TotalTokenCount = parsed.TotalTokens
                };
            return generated;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new EmbeddingProviderException(
                EmbeddingProviderError.Timeout,
                "The Voyage embedding request timed out.");
        }
        catch (Exception exception) when (
            exception is HttpRequestException or IOException)
        {
            throw new EmbeddingProviderException(
                EmbeddingProviderError.Unavailable,
                "The Voyage embedding provider could not be reached.",
                innerException: exception);
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);

        if (serviceKey is not null)
        {
            return null;
        }

        if (serviceType == typeof(EmbeddingGeneratorMetadata))
        {
            return _metadata;
        }

        return serviceType.IsInstanceOfType(this) ? this : null;
    }

    void IDisposable.Dispose()
    {
    }

    private void ValidateInputs(string[] inputs)
    {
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

    private static EmbeddingProviderException CreateStatusException(
        HttpStatusCode statusCode)
    {
        var error = statusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                EmbeddingProviderError.Authentication,
            (HttpStatusCode)429 =>
                EmbeddingProviderError.RateLimited,
            >= HttpStatusCode.InternalServerError =>
                EmbeddingProviderError.Unavailable,
            _ =>
                EmbeddingProviderError.RequestRejected
        };

        var message = error switch
        {
            EmbeddingProviderError.Authentication =>
                "The Voyage embedding provider rejected the configured credentials.",
            EmbeddingProviderError.RateLimited =>
                "The Voyage embedding provider rate limit was exceeded.",
            EmbeddingProviderError.Unavailable =>
                "The Voyage embedding provider is temporarily unavailable.",
            _ =>
                "The Voyage embedding provider rejected the request."
        };

        return new EmbeddingProviderException(
            error,
            message,
            (int)statusCode);
    }

    private static async Task<ParsedVoyageResponse> ParseResponseAsync(
        Stream responseStream,
        int inputCount,
        string requestedModel,
        int dimensions,
        CancellationToken cancellationToken)
    {
        JsonDocument document;
        try
        {
            document = await JsonDocument.ParseAsync(
                responseStream,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException exception)
        {
            throw InvalidResponse(exception);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("data", out var data)
                || data.ValueKind != JsonValueKind.Array
                || data.GetArrayLength() != inputCount
                || !root.TryGetProperty("model", out var modelElement)
                || modelElement.ValueKind != JsonValueKind.String)
            {
                throw InvalidResponse();
            }

            var model = modelElement.GetString();
            if (string.IsNullOrWhiteSpace(model)
                || model.Length > 128
                || model.Any(char.IsControl))
            {
                throw InvalidResponse();
            }

            var orderedVectors = new float[inputCount][];
            var seenIndexes = new bool[inputCount];

            foreach (var item in data.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object
                    || !item.TryGetProperty("index", out var indexElement)
                    || !indexElement.TryGetInt32(out var index)
                    || index < 0
                    || index >= inputCount
                    || seenIndexes[index]
                    || !item.TryGetProperty("embedding", out var vectorElement)
                    || vectorElement.ValueKind != JsonValueKind.Array
                    || vectorElement.GetArrayLength() != dimensions)
                {
                    throw InvalidResponse();
                }

                var vector = new float[dimensions];
                var vectorIndex = 0;
                foreach (var value in vectorElement.EnumerateArray())
                {
                    if (value.ValueKind != JsonValueKind.Number
                        || !value.TryGetSingle(out var number)
                        || !float.IsFinite(number))
                    {
                        throw InvalidResponse();
                    }

                    vector[vectorIndex++] = number;
                }

                seenIndexes[index] = true;
                orderedVectors[index] = vector;
            }

            if (seenIndexes.Any(seen => !seen))
            {
                throw InvalidResponse();
            }

            long? totalTokens = null;
            if (root.TryGetProperty("usage", out var usageElement))
            {
                if (usageElement.ValueKind != JsonValueKind.Object
                    || !usageElement.TryGetProperty("total_tokens", out var tokenElement)
                    || !tokenElement.TryGetInt64(out var tokenCount)
                    || tokenCount < 0)
                {
                    throw InvalidResponse();
                }

                totalTokens = tokenCount;
            }

            if (!string.Equals(model, requestedModel, StringComparison.Ordinal))
            {
                throw InvalidResponse();
            }

            return new ParsedVoyageResponse(
                orderedVectors,
                model,
                totalTokens);
        }
    }

    private static EmbeddingProviderException InvalidResponse(
        Exception? innerException = null) =>
        new(
            EmbeddingProviderError.InvalidResponse,
            "The Voyage embedding provider returned an invalid response.",
            innerException: innerException);

    private sealed record VoyageEmbeddingRequest(
        string[] Input,
        string Model,
        [property: System.Text.Json.Serialization.JsonPropertyName("output_dimension")]
        int OutputDimension,
        [property: System.Text.Json.Serialization.JsonPropertyName("input_type")]
        string? InputType);

    private sealed record ParsedVoyageResponse(
        float[][] Vectors,
        string Model,
        long? TotalTokens);
}
