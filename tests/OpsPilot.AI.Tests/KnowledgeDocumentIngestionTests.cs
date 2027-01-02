using System.Collections.Concurrent;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using OpsPilot.AI.Embeddings;
using OpsPilot.AI.Knowledge;
using OpsPilot.API.Contracts.Knowledge;
using OpsPilot.API.Controllers;
using Xunit;

namespace OpsPilot.AI.Tests;

public sealed class KnowledgeDocumentIngestionTests
{
    [Fact]
    public async Task New_document_is_embedded_in_bounded_ordered_batches()
    {
        var store = new FakeKnowledgeDocumentStore();
        var generator = new FakeEmbeddingGenerator();
        var service = CreateService(store, generator, maxBatchSize: 2);

        var result = await service.IngestAsync(
            "runbooks/synthetic.md",
            CreateLongDocument(),
            CancellationToken.None);

        Assert.Equal(KnowledgeDocumentIngestionStatus.Created, result.Status);
        Assert.True(result.ChunkCount > 2);
        Assert.Equal(result.ChunkCount, result.EmbeddingsGenerated);
        Assert.True(generator.BatchSizes.Count > 1);
        Assert.All(generator.BatchSizes, size => Assert.InRange(size, 1, 2));
        Assert.Equal(
            Enumerable.Range(1, result.ChunkCount)
                .Select(value => (float)value),
            store.StoredChunks.Select(chunk => chunk.Embedding[0]));
        Assert.Equal(1024, result.EmbeddingDimensions);
        Assert.Equal("voyage-4-lite", result.EmbeddingModel);
        Assert.NotNull(result.TotalTokens);
    }

    [Fact]
    public async Task Unchanged_compatible_document_skips_without_embedding_calls()
    {
        var store = new FakeKnowledgeDocumentStore();
        var generator = new FakeEmbeddingGenerator();
        var service = CreateService(store, generator);
        const string markdown = "# Stable\n\n## Purpose\n\nShort content.";

        var created = await service.IngestAsync(
            "runbooks/stable.md",
            markdown,
            CancellationToken.None);
        var requestCountAfterCreate = generator.BatchSizes.Count;
        var skipped = await service.IngestAsync(
            "runbooks/stable.md",
            markdown,
            CancellationToken.None);

        Assert.Equal(KnowledgeDocumentIngestionStatus.Created, created.Status);
        Assert.Equal(KnowledgeDocumentIngestionStatus.Skipped, skipped.Status);
        Assert.Equal(created.DocumentId, skipped.DocumentId);
        Assert.Equal(0, skipped.EmbeddingsGenerated);
        Assert.Equal(requestCountAfterCreate, generator.BatchSizes.Count);
    }

    [Fact]
    public async Task Changed_content_replaces_chunks_and_preserves_document_identity()
    {
        var store = new FakeKnowledgeDocumentStore();
        var service = CreateService(store, new FakeEmbeddingGenerator());
        var first = await service.IngestAsync(
            "runbooks/changed.md",
            "# First\n\n## Purpose\n\nFirst content.",
            CancellationToken.None);
        var previous = store.StoredDocument!;

        var updated = await service.IngestAsync(
            "runbooks/changed.md",
            "# Second\n\n## Purpose\n\nDifferent content.",
            CancellationToken.None);

        Assert.Equal(KnowledgeDocumentIngestionStatus.Updated, updated.Status);
        Assert.Equal(first.DocumentId, updated.DocumentId);
        Assert.NotEqual(first.ContentHash, updated.ContentHash);
        Assert.Equal(previous.CreatedAt, store.StoredDocument!.CreatedAt);
        Assert.True(store.StoredDocument.UpdatedAt >= previous.UpdatedAt);
    }

    [Fact]
    public async Task Incompatible_embedding_model_causes_reingestion()
    {
        var store = new FakeKnowledgeDocumentStore();
        var service = CreateService(store, new FakeEmbeddingGenerator());
        const string source = "runbooks/model.md";
        const string markdown = "# Model\n\n## Purpose\n\nStable content.";
        await service.IngestAsync(source, markdown, CancellationToken.None);
        store.ReplaceStoredChunkModel("legacy-model");

        var result = await service.IngestAsync(
            source,
            markdown,
            CancellationToken.None);

        Assert.Equal(KnowledgeDocumentIngestionStatus.Updated, result.Status);
        Assert.Equal("voyage-4-lite", store.StoredDocument!.Chunks[0].EmbeddingModel);
        Assert.True(result.EmbeddingsGenerated > 0);
    }

    [Fact]
    public async Task Changed_chunk_configuration_causes_reingestion()
    {
        var store = new FakeKnowledgeDocumentStore();
        const string source = "runbooks/chunking.md";
        const string markdown = "# Chunking\n\n## Purpose\n\nSame content.";
        var originalService = CreateService(
            store,
            new FakeEmbeddingGenerator(),
            chunkingOptions: CreateChunkingOptions(target: 40));
        var changedService = CreateService(
            store,
            new FakeEmbeddingGenerator(),
            chunkingOptions: CreateChunkingOptions(target: 50));
        var created = await originalService.IngestAsync(
            source,
            markdown,
            CancellationToken.None);

        var updated = await changedService.IngestAsync(
            source,
            markdown,
            CancellationToken.None);

        Assert.Equal(KnowledgeDocumentIngestionStatus.Created, created.Status);
        Assert.Equal(KnowledgeDocumentIngestionStatus.Updated, updated.Status);
        Assert.Equal(created.DocumentId, updated.DocumentId);
        Assert.True(updated.EmbeddingsGenerated > 0);
    }

    [Fact]
    public async Task Provider_order_is_preserved_when_chunks_are_persisted()
    {
        var store = new FakeKnowledgeDocumentStore();
        var generator = new FakeEmbeddingGenerator();
        var service = CreateService(store, generator, maxBatchSize: 2);

        var result = await service.IngestAsync(
            "runbooks/order.md",
            CreateLongDocument(),
            CancellationToken.None);

        Assert.Equal(
            Enumerable.Range(1, result.ChunkCount)
                .Select(value => (float)value),
            store.StoredChunks
                .OrderBy(chunk => chunk.ChunkIndex)
                .Select(chunk => chunk.Embedding[0]));
        Assert.Equal(
            Enumerable.Range(0, result.ChunkCount),
            store.StoredChunks
                .OrderBy(chunk => chunk.ChunkIndex)
                .Select(chunk => chunk.ChunkIndex));
    }

    [Fact]
    public async Task Wrong_embedding_count_fails_before_persistence()
    {
        var store = new FakeKnowledgeDocumentStore();
        var generator = new FakeEmbeddingGenerator
        {
            ReturnFewerVectors = true
        };
        var service = CreateService(store, generator);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.IngestAsync(
                "runbooks/count.md",
                "# Count\n\n## Purpose\n\nContent.",
                CancellationToken.None));

        Assert.Equal(0, store.CommitCalls);
    }

    [Fact]
    public async Task Invalid_vector_dimensions_and_non_finite_values_fail_before_persistence()
    {
        foreach (var generator in new[]
                 {
                     new FakeEmbeddingGenerator { VectorDimensions = 512 },
                     new FakeEmbeddingGenerator { ReturnNonFiniteVector = true }
                 })
        {
            var store = new FakeKnowledgeDocumentStore();
            var service = CreateService(store, generator);

            await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.IngestAsync(
                    "runbooks/vector.md",
                    "# Vector\n\n## Purpose\n\nContent.",
                    CancellationToken.None));

            Assert.Equal(0, store.CommitCalls);
        }
    }

    [Fact]
    public async Task Provider_failure_after_a_batch_does_not_write_the_document()
    {
        var store = new FakeKnowledgeDocumentStore();
        var generator = new FakeEmbeddingGenerator { FailOnCall = 2 };
        var service = CreateService(store, generator, maxBatchSize: 1);

        var exception = await Assert.ThrowsAsync<EmbeddingProviderException>(
            () => service.IngestAsync(
                "runbooks/provider-failure.md",
                CreateLongDocument(),
                CancellationToken.None));

        Assert.Equal(EmbeddingProviderError.Unavailable, exception.Error);
        Assert.Equal(0, store.CommitCalls);
        Assert.Null(store.StoredDocument);
    }

    [Fact]
    public async Task Cancellation_propagates_before_embedding_or_persistence()
    {
        var store = new FakeKnowledgeDocumentStore();
        var generator = new FakeEmbeddingGenerator();
        var service = CreateService(store, generator);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.IngestAsync(
                "runbooks/cancelled.md",
                "# Cancelled\n\n## Purpose\n\nContent.",
                cancellation.Token));

        Assert.Empty(generator.BatchSizes);
        Assert.Equal(0, store.CommitCalls);
    }

    [Fact]
    public async Task Failed_database_commit_preserves_the_previous_document_snapshot()
    {
        var store = new FakeKnowledgeDocumentStore();
        var service = CreateService(store, new FakeEmbeddingGenerator());
        const string source = "runbooks/commit-failure.md";
        var created = await service.IngestAsync(
            source,
            "# Original\n\n## Purpose\n\nOriginal content.",
            CancellationToken.None);
        var original = store.StoredDocument!;
        store.FailNextCommit = true;

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.IngestAsync(
                source,
                "# Replacement\n\n## Purpose\n\nReplacement content.",
                CancellationToken.None));

        Assert.Equal(created.ContentHash, store.StoredDocument!.ContentHash);
        Assert.Equal(original.Id, store.StoredDocument.Id);
        Assert.Equal(original.Chunks, store.StoredDocument.Chunks);
    }

    [Fact]
    public async Task Concurrent_same_source_ingestion_commits_one_document()
    {
        var store = new FakeKnowledgeDocumentStore { SynchronizeInitialReads = true };
        var service = CreateService(store, new FakeEmbeddingGenerator());
        const string source = "runbooks/concurrent.md";
        const string markdown = "# Concurrent\n\n## Purpose\n\nSame content.";

        var results = await Task.WhenAll(
            service.IngestAsync(source, markdown, CancellationToken.None),
            service.IngestAsync(source, markdown, CancellationToken.None));

        Assert.NotNull(store.StoredDocument);
        Assert.Equal(
            new[]
            {
                KnowledgeDocumentIngestionStatus.Created,
                KnowledgeDocumentIngestionStatus.Skipped
            }.OrderBy(status => status),
            results.Select(result => result.Status).OrderBy(status => status));
        Assert.Equal(1, store.PersistedDocumentCount);
    }

    [Theory]
    [InlineData("../secret.md", "# Secret")]
    [InlineData("runbooks/empty.md", " \r\n ")]
    [InlineData("runbooks/headings-only.md", "# Title\n\n## Empty")]
    public async Task Invalid_documents_fail_without_embedding_or_persistence(
        string source,
        string content)
    {
        var store = new FakeKnowledgeDocumentStore();
        var generator = new FakeEmbeddingGenerator();
        var service = CreateService(store, generator);

        await Assert.ThrowsAsync<InvalidKnowledgeDocumentException>(
            () => service.IngestAsync(
                source,
                content,
                CancellationToken.None));

        Assert.Empty(generator.BatchSizes);
        Assert.Equal(0, store.CommitCalls);
    }

    [Fact]
    public async Task Storage_dimension_mismatch_fails_before_embedding()
    {
        var store = new FakeKnowledgeDocumentStore();
        var generator = new FakeEmbeddingGenerator();
        var service = CreateService(
            store,
            generator,
            dimensions: 512);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.IngestAsync(
                "runbooks/wrong-dimensions.md",
                "# Wrong dimensions\n\n## Purpose\n\nContent.",
                CancellationToken.None));

        Assert.Empty(generator.BatchSizes);
        Assert.Equal(0, store.CommitCalls);
    }

    [Fact]
    public async Task Ingestion_and_read_endpoints_are_hidden_outside_development()
    {
        var controller = new KnowledgeDocumentIngestionController(
            new TestEnvironment("Production"),
            new ServiceCollection().BuildServiceProvider());

        var ingest = await controller.Ingest(
            new KnowledgeDocumentIngestRequest
            {
                Source = "runbooks/hidden.md",
                Content = "# Hidden"
            },
            CancellationToken.None);
        var list = await controller.List(cancellationToken: CancellationToken.None);
        var get = await controller.GetById(
            Guid.NewGuid(),
            CancellationToken.None);

        Assert.IsType<NotFoundResult>(ingest);
        Assert.IsType<NotFoundResult>(list);
        Assert.IsType<NotFoundResult>(get);
    }

    [Fact]
    public void Processing_fingerprint_and_complete_stored_chunks_gate_skips()
    {
        var options = CreateChunkingOptions();
        var fingerprint = KnowledgeProcessingFingerprint.Create(options, 1024);
        var sameFingerprint = KnowledgeProcessingFingerprint.Create(options, 1024);
        var changedFingerprint = KnowledgeProcessingFingerprint.Create(
            CreateChunkingOptions(target: 40),
            1024);
        var document = new StoredKnowledgeDocument(
            Guid.NewGuid(),
            "Title",
            "runbooks/fingerprint.md",
            new string('a', 64),
            fingerprint,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow,
            [
                new StoredKnowledgeChunk(
                    0,
                    "first chunk",
                    "voyage-4-lite",
                    1024,
                    DateTimeOffset.UtcNow),
                new StoredKnowledgeChunk(
                    1,
                    "second chunk",
                    "voyage-4-lite",
                    1024,
                    DateTimeOffset.UtcNow)
            ]);

        Assert.Equal(fingerprint, sameFingerprint);
        Assert.Matches("^[0-9a-f]{64}$", fingerprint);
        Assert.NotEqual(fingerprint, changedFingerprint);
        Assert.True(KnowledgeDocumentCompatibility.IsCompatible(
            document,
            new string('a', 64),
            fingerprint,
            "voyage-4-lite",
            1024,
            [
                new KnowledgeChunkContent(0, "first chunk"),
                new KnowledgeChunkContent(1, "second chunk")
            ]));
        Assert.False(KnowledgeDocumentCompatibility.IsCompatible(
            document with { ProcessingFingerprint = null },
            new string('a', 64),
            fingerprint,
            "voyage-4-lite",
            1024,
            [
                new KnowledgeChunkContent(0, "first chunk"),
                new KnowledgeChunkContent(1, "second chunk")
            ]));
        Assert.False(KnowledgeDocumentCompatibility.IsCompatible(
            document with
            {
                Chunks = document.Chunks
                    .Select(chunk => chunk with { EmbeddingDimensions = 512 })
                    .ToArray()
            },
            new string('a', 64),
            fingerprint,
            "voyage-4-lite",
            1024,
            [
                new KnowledgeChunkContent(0, "first chunk"),
                new KnowledgeChunkContent(1, "second chunk")
            ]));
        Assert.False(KnowledgeDocumentCompatibility.IsCompatible(
            document with { Chunks = [document.Chunks[1], document.Chunks[0]] },
            new string('a', 64),
            fingerprint,
            "voyage-4-lite",
            1024,
            [
                new KnowledgeChunkContent(0, "first chunk"),
                new KnowledgeChunkContent(1, "second chunk")
            ]));
        Assert.False(KnowledgeDocumentCompatibility.IsCompatible(
            document with
            {
                Chunks = document.Chunks
                    .Select((chunk, index) => index == 0
                        ? chunk with { Content = "tampered chunk" }
                        : chunk)
                    .ToArray()
            },
            new string('a', 64),
            fingerprint,
            "voyage-4-lite",
            1024,
            [
                new KnowledgeChunkContent(0, "first chunk"),
                new KnowledgeChunkContent(1, "second chunk")
            ]));
    }

    private static KnowledgeDocumentIngestionService CreateService(
        FakeKnowledgeDocumentStore store,
        FakeEmbeddingGenerator generator,
        int maxBatchSize = 4,
        KnowledgeChunkingOptions? chunkingOptions = null,
        int dimensions = 1024)
    {
        var options = chunkingOptions ?? CreateChunkingOptions();
        var embeddingService = new EmbeddingService(
            generator,
            Options.Create(new EmbeddingOptions
            {
                Model = "voyage-4-lite",
                Dimensions = dimensions,
                MaxBatchSize = maxBatchSize
            }));

        return new KnowledgeDocumentIngestionService(
            new KnowledgeDocumentProcessingService(
                new MarkdownDocumentParser(),
                new MarkdownDocumentChunker(options)),
            embeddingService,
            options,
            store);
    }

    private static KnowledgeChunkingOptions CreateChunkingOptions(
        int target = 32) =>
        new()
        {
            TargetTokens = target,
            OverlapTokens = 0,
            MaxChunkTokens = target + 10
        };

    private static string CreateLongDocument()
    {
        var paragraphs = Enumerable.Range(0, 24)
            .Select(index =>
                $"Diagnostic item {index} reports database connection failures.");

        return "# Synthetic Runbook\n\n## Evidence\n\n" +
            string.Join("\n\n", paragraphs);
    }

    private sealed class TestEnvironment(string environmentName)
        : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "OpsPilot.AI.Tests";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = string.Empty;
        public string EnvironmentName { get; set; } = environmentName;
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class FakeEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
    {
        private int _generatedVectorCount;
        private int _callCount;
        private readonly EmbeddingGeneratorMetadata _metadata = new(
            "fake",
            new Uri("https://fake.example"),
            "voyage-4-lite",
            1024);

        public ConcurrentBag<int> BatchSizes { get; } = [];

        public int VectorDimensions { get; init; } = 1024;

        public bool ReturnFewerVectors { get; init; }

        public bool ReturnNonFiniteVector { get; init; }

        public int? FailOnCall { get; init; }

        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values,
            EmbeddingGenerationOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var inputs = values.ToArray();
            var call = Interlocked.Increment(ref _callCount);
            BatchSizes.Add(inputs.Length);

            if (FailOnCall == call)
            {
                throw new EmbeddingProviderException(
                    EmbeddingProviderError.Unavailable,
                    "Embedding provider unavailable.");
            }

            var vectorCount = ReturnFewerVectors
                ? Math.Max(0, inputs.Length - 1)
                : inputs.Length;
            var generated = new GeneratedEmbeddings<Embedding<float>>(
                Enumerable.Range(0, vectorCount)
                    .Select(_ =>
                    {
                        var vector = new float[VectorDimensions];
                        vector[0] = Interlocked.Increment(
                            ref _generatedVectorCount);
                        if (ReturnNonFiniteVector)
                        {
                            vector[0] = float.NaN;
                        }

                        return new Embedding<float>(vector);
                    }));
            generated.Usage = new UsageDetails
            {
                InputTokenCount = inputs.Length,
                TotalTokenCount = inputs.Length * 7
            };

            return Task.FromResult(generated);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) =>
            serviceKey is null &&
            serviceType == typeof(EmbeddingGeneratorMetadata)
                ? _metadata
                : serviceKey is null && serviceType.IsInstanceOfType(this)
                    ? this
                    : null;

        void IDisposable.Dispose()
        {
        }
    }

    private sealed class FakeKnowledgeDocumentStore
        : IKnowledgeDocumentStore
    {
        private readonly ConcurrentDictionary<string, StoredKnowledgeDocument>
            _documents = new(StringComparer.Ordinal);
        private readonly SemaphoreSlim _commitLock = new(1, 1);
        private readonly TaskCompletionSource<bool> _initialReadBarrier =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _initialReadCount;

        public bool SynchronizeInitialReads { get; init; }

        public bool FailNextCommit { get; set; }

        public int CommitCalls { get; private set; }

        public int PersistedDocumentCount => _documents.Count;

        public StoredKnowledgeDocument? StoredDocument =>
            _documents.Values.SingleOrDefault();

        public IReadOnlyList<KnowledgeChunkWrite> StoredChunks { get; private set; } =
            [];

        public async Task<StoredKnowledgeDocument?> GetBySourceAsync(
            string source,
            CancellationToken cancellationToken)
        {
            _documents.TryGetValue(source, out var document);
            if (SynchronizeInitialReads &&
                Interlocked.Increment(ref _initialReadCount) <= 2)
            {
                if (_initialReadCount == 2)
                {
                    _initialReadBarrier.TrySetResult(true);
                }

                await _initialReadBarrier.Task.WaitAsync(cancellationToken);
            }

            return document;
        }

        public Task<StoredKnowledgeDocument?> GetByIdAsync(
            Guid id,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var document = _documents.Values
                .SingleOrDefault(item => item.Id == id);
            return Task.FromResult(document);
        }

        public Task<KnowledgeDocumentPage> GetPageAsync(
            int page,
            int pageSize,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var items = _documents.Values
                .OrderByDescending(document => document.UpdatedAt)
                .ThenBy(document => document.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(document => new KnowledgeDocumentListItem(
                    document.Id,
                    document.Title,
                    document.Source,
                    document.ContentHash,
                    document.CreatedAt,
                    document.UpdatedAt,
                    document.Chunks.Count))
                .ToArray();
            return Task.FromResult(new KnowledgeDocumentPage(
                items,
                page,
                pageSize,
                _documents.Count));
        }

        public async Task<KnowledgeDocumentCommitResult> CommitAsync(
            KnowledgeDocumentWrite candidate,
            CancellationToken cancellationToken)
        {
            CommitCalls++;
            await _commitLock.WaitAsync(cancellationToken);
            try
            {
                _documents.TryGetValue(candidate.Source, out var existing);
                if (KnowledgeDocumentCompatibility.IsCompatible(
                        existing,
                        candidate.ContentHash,
                        candidate.ProcessingFingerprint,
                        candidate.EmbeddingModel,
                        candidate.EmbeddingDimensions,
                        candidate.Chunks.Select(chunk =>
                                new KnowledgeChunkContent(
                                    chunk.ChunkIndex,
                                    chunk.Content))
                            .ToArray()))
                {
                    return new KnowledgeDocumentCommitResult(
                        KnowledgeDocumentIngestionStatus.Skipped,
                        existing!);
                }

                if (FailNextCommit)
                {
                    FailNextCommit = false;
                    throw new InvalidOperationException(
                        "Simulated database write failure.");
                }

                var now = candidate.Timestamp;
                var storedChunks = candidate.Chunks
                    .OrderBy(chunk => chunk.ChunkIndex)
                    .Select(chunk => new StoredKnowledgeChunk(
                        chunk.ChunkIndex,
                        chunk.Content,
                        candidate.EmbeddingModel,
                        candidate.EmbeddingDimensions,
                        now))
                    .ToArray();
                var document = new StoredKnowledgeDocument(
                    existing?.Id ?? Guid.NewGuid(),
                    candidate.Title,
                    candidate.Source,
                    candidate.ContentHash,
                    candidate.ProcessingFingerprint,
                    existing?.CreatedAt ?? now,
                    now,
                    storedChunks);

                _documents[candidate.Source] = document;
                StoredChunks = candidate.Chunks
                    .OrderBy(chunk => chunk.ChunkIndex)
                    .ToArray();

                return new KnowledgeDocumentCommitResult(
                    existing is null
                        ? KnowledgeDocumentIngestionStatus.Created
                        : KnowledgeDocumentIngestionStatus.Updated,
                    document);
            }
            finally
            {
                _commitLock.Release();
            }
        }

        public void ReplaceStoredChunkModel(string model)
        {
            var existing = StoredDocument
                ?? throw new InvalidOperationException(
                    "No stored document is available.");
            _documents[existing.Source] = existing with
            {
                Chunks = existing.Chunks
                    .Select(chunk => chunk with { EmbeddingModel = model })
                    .ToArray()
            };
        }
    }
}
