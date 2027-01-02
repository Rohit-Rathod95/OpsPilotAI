using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using OpsPilot.AI.Knowledge;
using OpsPilot.Infrastructure.Persistence.Entities;
using Pgvector;

namespace OpsPilot.Infrastructure.Persistence;

public sealed class KnowledgeDocumentStore(
    OpsPilotDbContext dbContext) : IKnowledgeDocumentStore
{
    public Task<StoredKnowledgeDocument?> GetBySourceAsync(
        string source,
        CancellationToken cancellationToken) =>
        LoadSnapshotAsync(
            document => document.Source == source,
            cancellationToken);

    public Task<StoredKnowledgeDocument?> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken) =>
        LoadSnapshotAsync(
            document => document.Id == id,
            cancellationToken);

    public async Task<KnowledgeDocumentPage> GetPageAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var totalCount = await dbContext.KnowledgeDocuments
            .AsNoTracking()
            .CountAsync(cancellationToken)
            .ConfigureAwait(false);

        var items = await dbContext.KnowledgeDocuments
            .AsNoTracking()
            .OrderByDescending(document => document.UpdatedAt)
            .ThenBy(document => document.Id)
            .Skip(checked((page - 1) * pageSize))
            .Take(pageSize)
            .Select(document => new KnowledgeDocumentListItem(
                document.Id,
                document.Title,
                document.Source,
                document.ContentHash,
                document.CreatedAt,
                document.UpdatedAt,
                document.Chunks.Count))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return new KnowledgeDocumentPage(items, page, pageSize, totalCount);
    }

    public async Task<KnowledgeDocumentCommitResult> CommitAsync(
        KnowledgeDocumentWrite candidate,
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        await AcquireSourceLockAsync(
                candidate.Source,
                transaction,
                cancellationToken)
            .ConfigureAwait(false);

        var current = await LoadSnapshotAsync(
                document => document.Source == candidate.Source,
                cancellationToken)
            .ConfigureAwait(false);

        if (KnowledgeDocumentCompatibility.IsCompatible(
                current,
                candidate.ContentHash,
                candidate.ProcessingFingerprint,
                candidate.EmbeddingModel,
                candidate.EmbeddingDimensions,
                candidate.Chunks.Select(chunk => new KnowledgeChunkContent(
                    chunk.ChunkIndex,
                    chunk.Content)).ToArray()))
        {
            await transaction.CommitAsync(cancellationToken)
                .ConfigureAwait(false);

            return new KnowledgeDocumentCommitResult(
                KnowledgeDocumentIngestionStatus.Skipped,
                current!);
        }

        var document = current is null
            ? new KnowledgeDocument
            {
                Id = Guid.NewGuid(),
                Title = candidate.Title,
                Source = candidate.Source,
                ContentHash = candidate.ContentHash,
                ProcessingFingerprint = candidate.ProcessingFingerprint,
                CreatedAt = candidate.Timestamp,
                UpdatedAt = candidate.Timestamp
            }
            : await dbContext.KnowledgeDocuments
                .SingleAsync(
                    item => item.Id == current.Id,
                    cancellationToken)
                .ConfigureAwait(false);

        var status = current is null
            ? KnowledgeDocumentIngestionStatus.Created
            : KnowledgeDocumentIngestionStatus.Updated;

        if (current is null)
        {
            dbContext.KnowledgeDocuments.Add(document);
        }
        else
        {
            document.Title = candidate.Title;
            document.ContentHash = candidate.ContentHash;
            document.ProcessingFingerprint = candidate.ProcessingFingerprint;
            document.UpdatedAt = candidate.Timestamp;
            await dbContext.KnowledgeChunks
                .Where(chunk => chunk.DocumentId == document.Id)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        var chunks = candidate.Chunks
            .Select(chunk => new KnowledgeChunk
            {
                Id = Guid.NewGuid(),
                DocumentId = document.Id,
                ChunkIndex = chunk.ChunkIndex,
                Content = chunk.Content,
                Embedding = new Vector(chunk.Embedding),
                EmbeddingModel = candidate.EmbeddingModel,
                CreatedAt = candidate.Timestamp
            })
            .ToArray();

        dbContext.KnowledgeChunks.AddRange(chunks);
        await dbContext.SaveChangesAsync(cancellationToken)
            .ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken)
            .ConfigureAwait(false);

        var committedDocument = new StoredKnowledgeDocument(
            document.Id,
            document.Title,
            document.Source,
            document.ContentHash,
            document.ProcessingFingerprint,
            document.CreatedAt,
            document.UpdatedAt,
            chunks.Select(chunk => ToStoredChunk(
                    chunk.ChunkIndex,
                    chunk.Content,
                    chunk.EmbeddingModel,
                    chunk.CreatedAt))
                .OrderBy(chunk => chunk.ChunkIndex)
                .ToArray());

        return new KnowledgeDocumentCommitResult(status, committedDocument);
    }

    private async Task<StoredKnowledgeDocument?> LoadSnapshotAsync(
        System.Linq.Expressions.Expression<Func<KnowledgeDocument, bool>> predicate,
        CancellationToken cancellationToken)
    {
        var document = await dbContext.KnowledgeDocuments
            .AsNoTracking()
            .Where(predicate)
            .Select(item => new
            {
                item.Id,
                item.Title,
                item.Source,
                item.ContentHash,
                item.ProcessingFingerprint,
                item.CreatedAt,
                item.UpdatedAt
            })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (document is null)
        {
            return null;
        }

        var chunks = await dbContext.KnowledgeChunks
            .AsNoTracking()
            .Where(chunk => chunk.DocumentId == document.Id)
            .OrderBy(chunk => chunk.ChunkIndex)
            .Select(chunk => new
            {
                chunk.ChunkIndex,
                chunk.Content,
                chunk.EmbeddingModel,
                chunk.CreatedAt
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return new StoredKnowledgeDocument(
            document.Id,
            document.Title,
            document.Source,
            document.ContentHash,
            document.ProcessingFingerprint,
            document.CreatedAt,
            document.UpdatedAt,
            chunks.Select(chunk => ToStoredChunk(
                    chunk.ChunkIndex,
                    chunk.Content,
                    chunk.EmbeddingModel,
                    chunk.CreatedAt))
                .ToArray());
    }

    private static StoredKnowledgeChunk ToStoredChunk(
        int index,
        string content,
        string model,
        DateTimeOffset createdAt) =>
        new(
            index,
            content,
            model,
            KnowledgeDocumentIngestionService.KnowledgeVectorDimensions,
            createdAt);

    private static async Task AcquireSourceLockAsync(
        string source,
        IDbContextTransaction transaction,
        CancellationToken cancellationToken)
    {
        var connection = transaction.GetDbTransaction().Connection
            ?? throw new InvalidOperationException(
                "The database transaction has no active connection.");
        await using var command = connection.CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText =
            "SELECT pg_advisory_xact_lock(hashtextextended(@source, 0));";

        var parameter = command.CreateParameter();
        parameter.ParameterName = "source";
        parameter.Value = source;
        command.Parameters.Add(parameter);

        await command.ExecuteScalarAsync(cancellationToken)
            .ConfigureAwait(false);
    }
}
