using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpsPilot.AI.Knowledge;
using OpsPilot.Infrastructure.DependencyInjection;
using OpsPilot.Infrastructure.Persistence;
using OpsPilot.Infrastructure.Persistence.Entities;
using Xunit;

namespace OpsPilot.AI.Tests;

public sealed class KnowledgeDocumentStoreIntegrationTests
{
    [PostgresVectorIntegrationFact]
    public async Task Replacement_is_atomic_and_failed_write_keeps_prior_chunks()
    {
        await using var provider = CreateProvider();
        var source = CreateSource();

        try
        {
            KnowledgeDocumentCommitResult created;
            await using (var scope = provider.CreateAsyncScope())
            {
                var store = scope.ServiceProvider
                    .GetRequiredService<IKnowledgeDocumentStore>();
                created = await store.CommitAsync(
                    CreateWrite(
                        source,
                        new string('a', 64),
                        [
                            new KnowledgeChunkWrite(
                                0,
                                "original chunk",
                                CreateVector(1))
                        ]),
                    CancellationToken.None);
            }

            Assert.Equal(KnowledgeDocumentIngestionStatus.Created, created.Status);

            KnowledgeDocumentCommitResult updated;
            await using (var scope = provider.CreateAsyncScope())
            {
                var store = scope.ServiceProvider
                    .GetRequiredService<IKnowledgeDocumentStore>();
                updated = await store.CommitAsync(
                    CreateWrite(
                        source,
                        new string('b', 64),
                        [
                            new KnowledgeChunkWrite(
                                0,
                                "replacement first chunk",
                                CreateVector(2)),
                            new KnowledgeChunkWrite(
                                1,
                                "replacement second chunk",
                                CreateVector(3))
                        ]),
                    CancellationToken.None);

                var invalidWrite = CreateWrite(
                    source,
                    new string('c', 64),
                    [
                        new KnowledgeChunkWrite(
                            0,
                            null!,
                            CreateVector(4))
                    ]);
                await Assert.ThrowsAsync<DbUpdateException>(
                    () => store.CommitAsync(
                        invalidWrite,
                        CancellationToken.None));
            }

            Assert.Equal(KnowledgeDocumentIngestionStatus.Updated, updated.Status);
            Assert.Equal(created.Document.Id, updated.Document.Id);
            Assert.Equal(created.Document.CreatedAt, updated.Document.CreatedAt);
            Assert.Equal(2, updated.Document.Chunks.Count);

            await using var verifyScope = provider.CreateAsyncScope();
            var verifyStore = verifyScope.ServiceProvider
                .GetRequiredService<IKnowledgeDocumentStore>();
            var persisted = await verifyStore.GetBySourceAsync(
                source,
                CancellationToken.None);

            Assert.NotNull(persisted);
            Assert.Equal(new string('b', 64), persisted.ContentHash);
            Assert.Equal(2, persisted.Chunks.Count);
            Assert.Equal(
                new[] { "replacement first chunk".Length, "replacement second chunk".Length },
                persisted.Chunks.Select(chunk => chunk.ContentLength));
        }
        finally
        {
            await DeleteDocumentAsync(provider, source);
        }
    }

    [PostgresVectorIntegrationFact]
    public async Task Database_unique_source_constraint_rejects_duplicate_rows()
    {
        await using var provider = CreateProvider();
        var source = CreateSource();
        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider
            .GetRequiredService<OpsPilotDbContext>();

        try
        {
            context.KnowledgeDocuments.Add(CreateEntity(source));
            await context.SaveChangesAsync();

            context.KnowledgeDocuments.Add(CreateEntity(source));
            await Assert.ThrowsAsync<DbUpdateException>(
                () => context.SaveChangesAsync());
        }
        finally
        {
            context.ChangeTracker.Clear();
            var persisted = await context.KnowledgeDocuments
                .SingleOrDefaultAsync(document => document.Source == source);
            if (persisted is not null)
            {
                context.KnowledgeDocuments.Remove(persisted);
                await context.SaveChangesAsync();
            }
        }
    }

    [PostgresVectorIntegrationFact]
    public async Task Concurrent_same_source_commits_are_serialized_across_scopes()
    {
        await using var provider = CreateProvider();
        var source = CreateSource();
        var candidate = CreateWrite(
            source,
            new string('e', 64),
            [
                new KnowledgeChunkWrite(
                    0,
                    "concurrent first chunk",
                    CreateVector(5)),
                new KnowledgeChunkWrite(
                    1,
                    "concurrent second chunk",
                    CreateVector(6))
            ]);

        try
        {
            var results = await Task.WhenAll(
                CommitInNewScopeAsync(provider, candidate),
                CommitInNewScopeAsync(provider, candidate));

            Assert.Equal(
                1,
                results.Count(result =>
                    result.Status == KnowledgeDocumentIngestionStatus.Created));
            Assert.Equal(
                1,
                results.Count(result =>
                    result.Status == KnowledgeDocumentIngestionStatus.Skipped));
            Assert.Equal(
                results[0].Document.Id,
                results[1].Document.Id);

            await using var scope = provider.CreateAsyncScope();
            var store = scope.ServiceProvider
                .GetRequiredService<IKnowledgeDocumentStore>();
            var persisted = await store.GetBySourceAsync(
                source,
                CancellationToken.None);
            Assert.NotNull(persisted);
            Assert.Equal(2, persisted.Chunks.Count);
            Assert.Equal(
                Enumerable.Range(0, 2),
                persisted.Chunks.Select(chunk => chunk.ChunkIndex));
        }
        finally
        {
            await DeleteDocumentAsync(provider, source);
        }
    }

    private static ServiceProvider CreateProvider()
    {
        var connectionString =
            Environment.GetEnvironmentVariable(
                "OPSPILOT_TEST_CONNECTION_STRING");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "The opt-in PostgreSQL test connection string is unavailable.");
        }

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:OpsPilotDb"] = connectionString
            })
            .Build();
        var services = new ServiceCollection();
        services.AddOpsPilotInfrastructure(configuration);
        return services.BuildServiceProvider();
    }

    private static async Task<KnowledgeDocumentCommitResult>
        CommitInNewScopeAsync(
            ServiceProvider provider,
            KnowledgeDocumentWrite candidate)
    {
        await using var scope = provider.CreateAsyncScope();
        return await scope.ServiceProvider
            .GetRequiredService<IKnowledgeDocumentStore>()
            .CommitAsync(candidate, CancellationToken.None);
    }

    private static async Task DeleteDocumentAsync(
        ServiceProvider provider,
        string source)
    {
        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider
            .GetRequiredService<OpsPilotDbContext>();
        var document = await context.KnowledgeDocuments
            .SingleOrDefaultAsync(item => item.Source == source);
        if (document is not null)
        {
            context.KnowledgeDocuments.Remove(document);
            await context.SaveChangesAsync();
        }
    }

    private static KnowledgeDocumentWrite CreateWrite(
        string source,
        string hash,
        IReadOnlyList<KnowledgeChunkWrite> chunks) =>
        new(
            "PostgreSQL integration test",
            source,
            hash,
            new string('d', 64),
            "integration-test",
            KnowledgeDocumentIngestionService.KnowledgeVectorDimensions,
            DateTimeOffset.UtcNow,
            chunks);

    private static KnowledgeDocument CreateEntity(string source)
    {
        var now = DateTimeOffset.UtcNow;
        return new KnowledgeDocument
        {
            Id = Guid.NewGuid(),
            Title = "Unique source constraint test",
            Source = source,
            ContentHash = new string('f', 64),
            CreatedAt = now,
            UpdatedAt = now
        };
    }

    private static float[] CreateVector(float firstValue)
    {
        var vector = new float[
            KnowledgeDocumentIngestionService.KnowledgeVectorDimensions];
        vector[0] = firstValue;
        return vector;
    }

    private static string CreateSource() =>
        $"integration-test:ingestion:{Guid.NewGuid():N}";
}
