using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using OpsPilot.AI.Embeddings;
using OpsPilot.AI.Providers;
using OpsPilot.API.Contracts.AI;
using OpsPilot.API.Controllers;
using Xunit;

namespace OpsPilot.AI.Tests;

public sealed class EmbeddingTests
{
    [Fact]
    public async Task Voyage_generator_restores_input_order_and_preserves_usage()
    {
        var handler = new FakeHttpHandler((_, _) =>
            Task.FromResult(JsonResponse(
                CreateResponse(
                    [
                        (1, 0f, true),
                        (0, 1f, true)
                    ],
                    includeUsage: true))));
        var generator = CreateGenerator(handler);

        var generated = await generator.GenerateAsync(
            ["first", "second"],
            EmbeddingRequestOptions.Create(
                EmbeddingInputType.Document,
                "voyage-4-lite",
                256));

        Assert.Equal(2, generated.Count);
        Assert.Equal(1f, generated[0].Vector.Span[0]);
        Assert.Equal(0f, generated[0].Vector.Span[1]);
        Assert.Equal(0f, generated[1].Vector.Span[0]);
        Assert.Equal(1f, generated[1].Vector.Span[1]);
        Assert.Equal(12L, generated.Usage?.TotalTokenCount);
    }

    [Theory]
    [InlineData(EmbeddingInputType.Document, "document")]
    [InlineData(EmbeddingInputType.Query, "query")]
    public async Task Input_type_is_mapped_to_the_voyage_request(
        EmbeddingInputType inputType,
        string expected)
    {
        string? requestBody = null;
        var handler = new FakeHttpHandler(async (request, cancellationToken) =>
        {
            requestBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            return JsonResponse(CreateResponse(
                [(0, 1f, true)],
                includeUsage: false));
        });
        var service = CreateService(CreateGenerator(handler));

        await service.GenerateAsync(
            ["one text"],
            inputType,
            CancellationToken.None);

        using var json = JsonDocument.Parse(requestBody!);
        Assert.Equal(expected, json.RootElement.GetProperty("input_type").GetString());
        Assert.Equal(256, json.RootElement.GetProperty("output_dimension").GetInt32());
    }

    [Fact]
    public async Task Missing_provider_usage_remains_unreported()
    {
        var generator = CreateGenerator(new FakeHttpHandler((_, _) =>
            Task.FromResult(JsonResponse(
                CreateResponse([(0, 1f, true)], includeUsage: false)))));

        var generated = await generator.GenerateAsync(["text"]);

        Assert.Null(generated.Usage);
    }

    [Theory]
    [InlineData(401, EmbeddingProviderError.Authentication)]
    [InlineData(403, EmbeddingProviderError.Authentication)]
    [InlineData(429, EmbeddingProviderError.RateLimited)]
    [InlineData(500, EmbeddingProviderError.Unavailable)]
    [InlineData(400, EmbeddingProviderError.RequestRejected)]
    public async Task Provider_status_codes_are_mapped_without_returning_body(
        int statusCode,
        EmbeddingProviderError expectedError)
    {
        var handler = new FakeHttpHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage((HttpStatusCode)statusCode)
            {
                Content = new StringContent("sensitive provider response")
            }));
        var generator = CreateGenerator(handler);

        var exception = await Assert.ThrowsAsync<EmbeddingProviderException>(
            () => generator.GenerateAsync(["text"]));

        Assert.Equal(expectedError, exception.Error);
        Assert.DoesNotContain("sensitive", exception.Message);
        Assert.Equal(statusCode, exception.ProviderStatusCode);
    }

    [Fact]
    public async Task Network_failures_are_reported_safely()
    {
        var handler = new FakeHttpHandler((_, _) =>
            throw new HttpRequestException("private network detail"));
        var generator = CreateGenerator(handler);

        var exception = await Assert.ThrowsAsync<EmbeddingProviderException>(
            () => generator.GenerateAsync(["text"]));

        Assert.Equal(EmbeddingProviderError.Unavailable, exception.Error);
        Assert.DoesNotContain("private network detail", exception.Message);
    }

    [Fact]
    public async Task Provider_timeout_is_reported_and_caller_cancellation_propagates()
    {
        var delayedHandler = new FakeHttpHandler(async (_, cancellationToken) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            return JsonResponse(CreateResponse(
                [(0, 1f, true)],
                includeUsage: false));
        });
        var timedGenerator = CreateGenerator(delayedHandler, timeoutSeconds: 1);

        var timeout = await Assert.ThrowsAsync<EmbeddingProviderException>(
            () => timedGenerator.GenerateAsync(["text"]));
        Assert.Equal(EmbeddingProviderError.Timeout, timeout.Error);

        var cancelledGenerator = CreateGenerator(new FakeHttpHandler(
            (_, _) => throw new InvalidOperationException("Request should not be sent.")));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => cancelledGenerator.GenerateAsync(
                ["text"],
                cancellationToken: cancellation.Token));
    }

    [Theory]
    [InlineData("not-json")]
    [InlineData("""{"model":"voyage-4-lite","data":[]}""")]
    [InlineData("""{"model":"voyage-4-lite","data":[{"index":0,"embedding":[]}]}""")]
    public async Task Malformed_or_incomplete_provider_responses_are_rejected(
        string responseBody)
    {
        var generator = CreateGenerator(new FakeHttpHandler((_, _) =>
            Task.FromResult(JsonResponse(responseBody))));

        var exception = await Assert.ThrowsAsync<EmbeddingProviderException>(
            () => generator.GenerateAsync(["text"]));

        Assert.Equal(EmbeddingProviderError.InvalidResponse, exception.Error);
    }

    [Fact]
    public async Task Duplicate_provider_indexes_are_rejected()
    {
        var response = CreateResponse(
            [
                (0, 1f, true),
                (0, 0f, true)
            ],
            includeUsage: false);
        var generator = CreateGenerator(new FakeHttpHandler((_, _) =>
            Task.FromResult(JsonResponse(response))));

        var exception = await Assert.ThrowsAsync<EmbeddingProviderException>(
            () => generator.GenerateAsync(["first", "second"]));

        Assert.Equal(EmbeddingProviderError.InvalidResponse, exception.Error);
    }

    [Fact]
    public async Task Unexpected_dimensions_and_non_finite_numbers_are_rejected()
    {
        var wrongDimension = new
        {
            model = "voyage-4-lite",
            data = new[]
            {
                new { index = 0, embedding = new float[255] }
            }
        };
        var dimensionGenerator = CreateGenerator(new FakeHttpHandler((_, _) =>
            Task.FromResult(JsonResponse(JsonSerializer.Serialize(wrongDimension)))));
        var dimensionError = await Assert.ThrowsAsync<EmbeddingProviderException>(
            () => dimensionGenerator.GenerateAsync(["text"]));
        Assert.Equal(EmbeddingProviderError.InvalidResponse, dimensionError.Error);

        var nonFiniteResponse =
            """{"model":"voyage-4-lite","data":[{"index":0,"embedding":[NaN]}]}""";
        var nonFiniteGenerator = CreateGenerator(new FakeHttpHandler((_, _) =>
            Task.FromResult(JsonResponse(nonFiniteResponse))));
        var nonFiniteError = await Assert.ThrowsAsync<EmbeddingProviderException>(
            () => nonFiniteGenerator.GenerateAsync(["text"]));
        Assert.Equal(EmbeddingProviderError.InvalidResponse, nonFiniteError.Error);
    }

    [Fact]
    public async Task Generator_rejects_empty_text_and_excessive_batch()
    {
        var generator = CreateGenerator(
            new FakeHttpHandler((_, _) =>
                throw new InvalidOperationException("Request should not be sent.")),
            maxBatchSize: 1);

        await Assert.ThrowsAsync<EmbeddingRequestException>(
            () => generator.GenerateAsync([]));
        await Assert.ThrowsAsync<EmbeddingRequestException>(
            () => generator.GenerateAsync([" "]));
        await Assert.ThrowsAsync<EmbeddingRequestException>(
            () => generator.GenerateAsync(["one", "two"]));
        await Assert.ThrowsAsync<EmbeddingRequestException>(
            () => generator.GenerateAsync(["x".PadRight(32_001, 'x')]));
    }

    [Fact]
    public async Task Missing_credentials_fail_only_when_embedding_is_requested()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AI:ApiKey"] = "test-key",
                ["AI:BaseUrl"] = "https://api.groq.com/openai/v1",
                ["AI:Model"] = "test-model"
            })
            .Build();
        services.AddOpsPilotAI(configuration);
        using var provider = services.BuildServiceProvider();

        Assert.NotNull(provider.GetRequiredService<IChatClient>());
        Assert.NotNull(provider.GetRequiredKeyedService<IChatClient>(
            AiClientKeys.Automatic));

        var embeddingService =
            provider.GetRequiredService<EmbeddingService>();
        var exception = await Assert.ThrowsAsync<EmbeddingProviderException>(
            () => embeddingService.GenerateQueryAsync("a test query"));
        Assert.Equal(EmbeddingProviderError.MissingCredentials, exception.Error);
    }

    [Fact]
    public async Task Similarity_endpoint_ranks_fake_vectors_by_cosine_similarity()
    {
        var generator = new FakeEmbeddingGenerator(text => text switch
        {
            "query" or "same" => Vector(1, 0),
            "orthogonal" => Vector(0, 1),
            "opposite" => Vector(-1, 0),
            _ => Vector(0, 0)
        });
        var controller = new EmbeddingsController(
            CreateService(generator, maxBatchSize: 16),
            CreateEnvironment("Development"));

        var action = await controller.Similarity(
            new EmbeddingSimilarityRequest
            {
                Query = "query",
                Documents = ["orthogonal", "opposite", "same"]
            },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(action);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(ok.Value));
        var ranked = json.RootElement.GetProperty("Documents")
            .EnumerateArray()
            .Select(item => item.GetProperty("Text").GetString())
            .ToArray();
        Assert.Equal(new[] { "same", "orthogonal", "opposite" }, ranked);
    }

    [Fact]
    public async Task Embedding_endpoints_are_unavailable_outside_development()
    {
        var generator = new FakeEmbeddingGenerator(_ => Vector(1, 0));
        var controller = new EmbeddingsController(
            CreateService(generator),
            CreateEnvironment("Production"));

        var generate = await controller.Generate(
            new EmbeddingGenerateRequest { Texts = ["text"] },
            CancellationToken.None);
        var similarity = await controller.Similarity(
            new EmbeddingSimilarityRequest
            {
                Query = "query",
                Documents = ["document"]
            },
            CancellationToken.None);

        Assert.IsType<NotFoundResult>(generate);
        Assert.IsType<NotFoundResult>(similarity);
        Assert.Equal(0, generator.RequestCount);
    }

    [Fact]
    public void Cosine_similarity_handles_common_geometries()
    {
        Assert.Equal(1d, VectorSimilarity.CosineSimilarity(
            [1, 0],
            [1, 0]), 10);
        Assert.Equal(0d, VectorSimilarity.CosineSimilarity(
            [1, 0],
            [0, 1]), 10);
        Assert.Equal(-1d, VectorSimilarity.CosineSimilarity(
            [1, 0],
            [-1, 0]), 10);
    }

    [Fact]
    public void Cosine_similarity_rejects_invalid_vectors()
    {
        Assert.Throws<ArgumentException>(() =>
            VectorSimilarity.CosineSimilarity([], []));
        Assert.Throws<ArgumentException>(() =>
            VectorSimilarity.CosineSimilarity([1], [1, 2]));
        Assert.Throws<ArgumentException>(() =>
            VectorSimilarity.CosineSimilarity([0, 0], [1, 0]));
        Assert.Throws<ArgumentException>(() =>
            VectorSimilarity.CosineSimilarity([float.NaN], [1]));
        Assert.Throws<ArgumentException>(() =>
            VectorSimilarity.CosineSimilarity([float.PositiveInfinity], [1]));
    }

    [Fact]
    public void Embedding_options_restrict_provider_endpoint_and_configuration_ranges()
    {
        Assert.Throws<InvalidOperationException>(() =>
            new EmbeddingOptions
            {
                BaseUrl = "https://other.example/v1/"
            }.Validate());
        Assert.Throws<InvalidOperationException>(() =>
            new EmbeddingOptions
            {
                Dimensions = 123
            }.Validate());
        Assert.Throws<InvalidOperationException>(() =>
            new EmbeddingOptions
            {
                MaxBatchSize = 17
            }.Validate());
    }

    private static VoyageEmbeddingGenerator CreateGenerator(
        FakeHttpHandler handler,
        int timeoutSeconds = 30,
        int maxBatchSize = 2,
        string? apiKey = "test-voyage-key")
    {
        var options = CreateOptions(timeoutSeconds, maxBatchSize, apiKey);
        var client = new HttpClient(handler)
        {
            BaseAddress = new Uri(options.BaseUrl)
        };
        return new VoyageEmbeddingGenerator(client, Options.Create(options));
    }

    private static EmbeddingOptions CreateOptions(
        int timeoutSeconds = 30,
        int maxBatchSize = 2,
        string? apiKey = "test-voyage-key") =>
        new()
        {
            ApiKey = apiKey,
            Dimensions = 256,
            MaxBatchSize = maxBatchSize,
            TimeoutSeconds = timeoutSeconds
        };

    private static EmbeddingService CreateService(
        IEmbeddingGenerator<string, Embedding<float>> generator,
        int maxBatchSize = 2) =>
        new(
            generator,
            Options.Create(CreateOptions(maxBatchSize: maxBatchSize)));

    private static HttpResponseMessage JsonResponse(string content) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(
                content,
                Encoding.UTF8,
                "application/json")
        };

    private static string CreateResponse(
        (int Index, float FirstValue, bool ValidDimension)[] vectors,
        bool includeUsage = true)
    {
        var data = vectors.Select(item =>
        {
            var vector = new float[item.ValidDimension ? 256 : 255];
            vector[0] = item.FirstValue;
            if (vector.Length > 1)
            {
                vector[1] = item.FirstValue == 1 ? 0 : 1;
            }

            return new
            {
                index = item.Index,
                embedding = vector
            };
        });

        var result = new Dictionary<string, object?>
        {
            ["model"] = "voyage-4-lite",
            ["data"] = data
        };
        if (includeUsage)
        {
            result["usage"] = new { total_tokens = 12 };
        }

        return JsonSerializer.Serialize(result);
    }

    private static float[] Vector(float first, float second)
    {
        var vector = new float[256];
        vector[0] = first;
        vector[1] = second;
        return vector;
    }

    private static TestWebHostEnvironment CreateEnvironment(string name) =>
        new() { EnvironmentName = name };

    private sealed class FakeHttpHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }

    private sealed class FakeEmbeddingGenerator(
        Func<string, float[]> vectorFactory)
        : IEmbeddingGenerator<string, Embedding<float>>
    {
        private readonly EmbeddingGeneratorMetadata _metadata =
            new("test", new Uri("https://example.test"), "voyage-4-lite", 256);

        public int RequestCount { get; private set; }

        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values,
            EmbeddingGenerationOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RequestCount++;
            var generated = new GeneratedEmbeddings<Embedding<float>>(
                values.Select(value =>
                    new Embedding<float>(vectorFactory(value))));
            generated.Usage = new UsageDetails
            {
                InputTokenCount = 1,
                TotalTokenCount = 1
            };
            return Task.FromResult(generated);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) =>
            serviceKey is null && serviceType == typeof(EmbeddingGeneratorMetadata)
                ? _metadata
                : serviceKey is null && serviceType.IsInstanceOfType(this)
                    ? this
                    : null;

        void IDisposable.Dispose()
        {
        }
    }

    private sealed class TestWebHostEnvironment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "OpsPilot.AI.Tests";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = string.Empty;
        public string EnvironmentName { get; set; } = "Development";
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
