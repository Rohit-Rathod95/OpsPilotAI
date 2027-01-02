using System.Diagnostics;
using OpsPilot.AI.Embeddings;

namespace OpsPilot.AI.Knowledge;

public sealed class KnowledgeDocumentIngestionService(
    KnowledgeDocumentProcessingService processingService,
    EmbeddingService embeddingService,
    KnowledgeChunkingOptions chunkingOptions,
    IKnowledgeDocumentStore documentStore)
    : IKnowledgeDocumentIngestionService
{
    public const int KnowledgeVectorDimensions = 1024;
    public const int MaximumStoredEmbeddingModelLength = 100;

    public async Task<KnowledgeDocumentIngestionResult> IngestAsync(
        string source,
        string markdown,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        cancellationToken.ThrowIfCancellationRequested();

        var processed = processingService.Process(source, markdown);
        if (processed.Chunks.Count == 0)
        {
            throw new InvalidKnowledgeDocumentException(
                "Markdown content does not contain any chunkable sections.");
        }

        var embeddingModel = embeddingService.Model;
        var dimensions = embeddingService.Dimensions;
        if (dimensions != KnowledgeVectorDimensions)
        {
            throw new InvalidOperationException(
                "Knowledge storage requires 1024-dimensional embeddings.");
        }

        if (string.IsNullOrWhiteSpace(embeddingModel) ||
            embeddingModel.Length > MaximumStoredEmbeddingModelLength)
        {
            throw new InvalidOperationException(
                "The configured embedding model cannot be stored for knowledge chunks.");
        }

        var maximumBatchSize = embeddingService.MaxBatchSize;
        if (maximumBatchSize < 1)
        {
            throw new InvalidOperationException(
                "The configured embedding batch size must be greater than zero.");
        }

        var fingerprint = KnowledgeProcessingFingerprint.Create(
            chunkingOptions,
            dimensions);
        var expectedChunks = processed.Chunks
            .Select(chunk => new KnowledgeChunkContent(
                chunk.ChunkIndex,
                chunk.Content))
            .ToArray();
        var existing = await documentStore.GetBySourceAsync(
            processed.Document.SourceIdentifier,
            cancellationToken).ConfigureAwait(false);

        if (KnowledgeDocumentCompatibility.IsCompatible(
                existing,
                processed.Document.ContentHash,
                fingerprint,
                embeddingModel,
                dimensions,
                expectedChunks))
        {
            stopwatch.Stop();
            return CreateResult(
                existing!,
                KnowledgeDocumentIngestionStatus.Skipped,
                embeddingModel,
                dimensions,
                generatedCount: 0,
                totalTokens: null,
                stopwatch.ElapsedMilliseconds);
        }

        var vectors = new List<float[]>(processed.Chunks.Count);
        long totalTokens = 0;
        var hasCompleteTokenUsage = true;

        for (var offset = 0;
             offset < processed.Chunks.Count;
             offset += maximumBatchSize)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var batch = processed.Chunks
                .Skip(offset)
                .Take(maximumBatchSize)
                .ToArray();
            var generated = await embeddingService.GenerateDocumentsAsync(
                    batch.Select(chunk => chunk.Content),
                    cancellationToken)
                .ConfigureAwait(false);

            ValidateBatch(generated, batch.Length, embeddingModel, dimensions);
            vectors.AddRange(generated.Embeddings);

            if (generated.TotalTokens is >= 0)
            {
                totalTokens = checked(totalTokens + generated.TotalTokens.Value);
            }
            else
            {
                hasCompleteTokenUsage = false;
            }
        }

        if (vectors.Count != processed.Chunks.Count)
        {
            throw new InvalidOperationException(
                "Embedding generation did not return one vector per chunk.");
        }

        var timestamp = DateTimeOffset.UtcNow;
        var write = new KnowledgeDocumentWrite(
            processed.Document.Title,
            processed.Document.SourceIdentifier,
            processed.Document.ContentHash,
            fingerprint,
            embeddingModel,
            dimensions,
            timestamp,
            processed.Chunks
                .Select((chunk, index) => new KnowledgeChunkWrite(
                    chunk.ChunkIndex,
                    chunk.Content,
                    vectors[index]))
                .ToArray());

        cancellationToken.ThrowIfCancellationRequested();
        var committed = await documentStore.CommitAsync(
                write,
                cancellationToken)
            .ConfigureAwait(false);
        stopwatch.Stop();

        return CreateResult(
            committed.Document,
            committed.Status,
            embeddingModel,
            dimensions,
            vectors.Count,
            hasCompleteTokenUsage ? totalTokens : null,
            stopwatch.ElapsedMilliseconds);
    }

    public Task<KnowledgeDocumentPage> ListAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken) =>
        documentStore.GetPageAsync(page, pageSize, cancellationToken);

    public Task<StoredKnowledgeDocument?> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken) =>
        documentStore.GetByIdAsync(id, cancellationToken);

    private static void ValidateBatch(
        EmbeddingGenerationResult generated,
        int requestedCount,
        string expectedModel,
        int expectedDimensions)
    {
        if (generated.Embeddings.Count != requestedCount)
        {
            throw new InvalidOperationException(
                "The embedding provider returned an unexpected number of vectors.");
        }

        if (generated.Dimensions != expectedDimensions ||
            !string.Equals(
                generated.Model,
                expectedModel,
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "The embedding provider returned incompatible model metadata.");
        }

        foreach (var vector in generated.Embeddings)
        {
            if (vector.Length != expectedDimensions ||
                vector.Any(value => !float.IsFinite(value)))
            {
                throw new InvalidOperationException(
                    "The embedding provider returned an invalid vector.");
            }
        }
    }

    private static KnowledgeDocumentIngestionResult CreateResult(
        StoredKnowledgeDocument document,
        KnowledgeDocumentIngestionStatus status,
        string embeddingModel,
        int dimensions,
        int generatedCount,
        long? totalTokens,
        long durationMilliseconds) =>
        new(
            document.Id,
            document.Title,
            document.Source,
            document.ContentHash,
            status,
            document.Chunks.Count,
            generatedCount,
            embeddingModel,
            dimensions,
            totalTokens,
            durationMilliseconds);
}
