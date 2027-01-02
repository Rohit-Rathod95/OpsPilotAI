using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpsPilot.AI.Providers;
using OpsPilot.AI.Knowledge;
using OpsPilot.API.Controllers;
using OpsPilot.Infrastructure.DependencyInjection;
using OpsPilot.Infrastructure.Persistence;
using OpsPilot.Infrastructure.Persistence.Entities;
using Pgvector;
using Pgvector.EntityFrameworkCore;
using Xunit;

namespace OpsPilot.AI.Tests;

public sealed class KnowledgePersistenceTests
{
    [Fact]
    public void Model_maps_knowledge_tables_and_snake_case_columns()
    {
        using var context = CreateContext();
        var model = context.Model;

        var document = model.FindEntityType(typeof(KnowledgeDocument))!;
        var chunk = model.FindEntityType(typeof(KnowledgeChunk))!;
        var documentTable = StoreObjectIdentifier.Table(
            "knowledge_documents",
            "opspilot");
        var chunkTable = StoreObjectIdentifier.Table(
            "knowledge_chunks",
            "opspilot");

        Assert.Equal("opspilot", document.GetSchema());
        Assert.Equal("knowledge_documents", document.GetTableName());
        Assert.Equal("opspilot", chunk.GetSchema());
        Assert.Equal("knowledge_chunks", chunk.GetTableName());

        Assert.Equal("id", document.FindProperty(nameof(KnowledgeDocument.Id))!
            .GetColumnName(documentTable));
        Assert.Equal("content_hash",
            document.FindProperty(nameof(KnowledgeDocument.ContentHash))!
                .GetColumnName(documentTable));
        Assert.Equal("created_at",
            document.FindProperty(nameof(KnowledgeDocument.CreatedAt))!
                .GetColumnName(documentTable));
        Assert.Equal("updated_at",
            document.FindProperty(nameof(KnowledgeDocument.UpdatedAt))!
                .GetColumnName(documentTable));
        Assert.Equal("document_id",
            chunk.FindProperty(nameof(KnowledgeChunk.DocumentId))!
                .GetColumnName(chunkTable));
        Assert.Equal("chunk_index",
            chunk.FindProperty(nameof(KnowledgeChunk.ChunkIndex))!
                .GetColumnName(chunkTable));
        Assert.Equal("embedding_model",
            chunk.FindProperty(nameof(KnowledgeChunk.EmbeddingModel))!
                .GetColumnName(chunkTable));
        Assert.Equal("extensions.vector(1024)",
            chunk.FindProperty(nameof(KnowledgeChunk.Embedding))!
                .GetColumnType());

        Assert.Equal(
            new[]
            {
                "content_hash", "created_at", "id", "processing_fingerprint",
                "source", "title", "updated_at"
            },
            document.GetProperties()
                .Select(property => property.GetColumnName(documentTable))
                .OrderBy(column => column, StringComparer.Ordinal));
        Assert.Equal(
            new[]
            {
                "chunk_index", "content", "created_at", "document_id",
                "embedding", "embedding_model", "id"
            },
            chunk.GetProperties()
                .Select(property => property.GetColumnName(chunkTable))
                .OrderBy(column => column, StringComparer.Ordinal));
        Assert.Equal(250,
            document.FindProperty(nameof(KnowledgeDocument.Title))!
                .GetMaxLength());
        Assert.Equal(500,
            document.FindProperty(nameof(KnowledgeDocument.Source))!
                .GetMaxLength());
        Assert.Equal(64,
            document.FindProperty(nameof(KnowledgeDocument.ContentHash))!
                .GetMaxLength());
        Assert.Equal(64,
            document.FindProperty(
                    nameof(KnowledgeDocument.ProcessingFingerprint))!
                .GetMaxLength());
        Assert.True(
            document.FindProperty(
                    nameof(KnowledgeDocument.ProcessingFingerprint))!
                .IsNullable);
        Assert.Equal(100,
            chunk.FindProperty(nameof(KnowledgeChunk.EmbeddingModel))!
                .GetMaxLength());
        Assert.All(
            document.GetProperties()
                .Where(property =>
                    property.ClrType == typeof(DateTimeOffset)),
            property => Assert.Equal(
                "timestamp with time zone",
                property.GetColumnType()));
        Assert.Equal(
            "timestamp with time zone",
            chunk.FindProperty(nameof(KnowledgeChunk.CreatedAt))!
                .GetColumnType());
    }

    [Fact]
    public void Model_configures_keys_indexes_checks_and_cascade_delete()
    {
        using var context = CreateContext();
        var designModel = context.GetService<IDesignTimeModel>().Model;
        var document = designModel.FindEntityType(typeof(KnowledgeDocument))!;
        var chunk = designModel.FindEntityType(typeof(KnowledgeChunk))!;

        Assert.Equal(
            nameof(KnowledgeDocument.Id),
            document.FindPrimaryKey()!.Properties.Single().Name);
        Assert.Equal(
            nameof(KnowledgeChunk.Id),
            chunk.FindPrimaryKey()!.Properties.Single().Name);

        Assert.Contains(
            document.GetIndexes(),
            index => index.IsUnique &&
                index.Properties.Select(property => property.Name)
                    .SequenceEqual(new[] { nameof(KnowledgeDocument.Source) }));
        Assert.Contains(
            chunk.GetIndexes(),
            index => index.IsUnique &&
                index.Properties.Select(property => property.Name)
                    .SequenceEqual(new[]
                    {
                        nameof(KnowledgeChunk.DocumentId),
                        nameof(KnowledgeChunk.ChunkIndex)
                    }));
        Assert.Contains(
            chunk.GetIndexes(),
            index => index.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(KnowledgeChunk.EmbeddingModel) }));

        var foreignKey = Assert.Single(chunk.GetForeignKeys());
        Assert.Equal(
            nameof(KnowledgeChunk.DocumentId),
            foreignKey.Properties.Single().Name);
        Assert.Equal(DeleteBehavior.Cascade, foreignKey.DeleteBehavior);
        var vectorExtension =
            Assert.Single(designModel.GetPostgresExtensions());
        Assert.Equal("extensions", vectorExtension.Schema);
        Assert.Equal("vector", vectorExtension.Name);

        Assert.Contains(
            document.GetCheckConstraints(),
            constraint => constraint.Sql.Contains(
                "content_hash",
                StringComparison.Ordinal));
        Assert.Contains(
            document.GetCheckConstraints(),
            constraint => constraint.Sql.Contains(
                "processing_fingerprint",
                StringComparison.Ordinal));
        Assert.Contains(
            chunk.GetCheckConstraints(),
            constraint => constraint.Sql.Contains(
                "chunk_index >= 0",
                StringComparison.Ordinal));
    }

    [Fact]
    public void Api_service_provider_builds_without_database_configuration()
    {
        var builder = WebApplication.CreateBuilder(
            new WebApplicationOptions
            {
                EnvironmentName = "Development"
            });
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AI:ApiKey"] = "unit-test-key",
                ["AI:BaseUrl"] = "http://localhost/v1",
                ["AI:Model"] = "unit-test-model"
            })
            .Build();

        builder.Services.AddOpsPilotAI(configuration);
        builder.Services.AddOpsPilotKnowledgeProcessing(configuration);
        builder.Services.AddOpsPilotInfrastructure(configuration);
        builder.Services.AddControllers()
            .AddApplicationPart(typeof(KnowledgeDatabaseController).Assembly);

        using var app = builder.Build();
        app.MapControllers();

        Assert.NotNull(app.Services.GetRequiredService<ILoggerFactory>());
        Assert.NotNull(
            app.Services.GetRequiredService<
                KnowledgeDocumentProcessingService>());
    }

    [Fact]
    public void Requesting_database_context_without_configuration_fails_clearly()
    {
        var services = new ServiceCollection();
        services.AddOpsPilotInfrastructure(
            new ConfigurationBuilder().Build());

        using var provider = services.BuildServiceProvider();

        var exception = Assert.Throws<DatabaseConfigurationException>(
            () => provider.GetRequiredService<OpsPilotDbContext>());

        Assert.Contains(
            "ConnectionStrings:OpsPilotDb",
            exception.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Infrastructure_requires_verified_tls_and_accepts_postgres_uris()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:OpsPilotDb"] =
                    "postgresql://test_user:test_password@localhost:5432/test_db?sslmode=require"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddOpsPilotInfrastructure(configuration);

        using var provider = services.BuildServiceProvider();
        using var context = provider.GetRequiredService<OpsPilotDbContext>();
        var connectionString = new Npgsql.NpgsqlConnectionStringBuilder(
            context.Database.GetDbConnection().ConnectionString);

        Assert.Equal(Npgsql.SslMode.VerifyFull, connectionString.SslMode);
        Assert.Equal(10, connectionString.Timeout);
        Assert.Equal(15, connectionString.CommandTimeout);
    }

    private static OpsPilotDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<OpsPilotDbContext>()
            .UseNpgsql(
                "Host=localhost;Database=metadata_only;Username=metadata_only",
                npgsqlOptions => npgsqlOptions.UseVector())
            .Options;

        return new OpsPilotDbContext(options);
    }
}

public sealed class PostgresVectorIntegrationFactAttribute : FactAttribute
{
    public PostgresVectorIntegrationFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(
                Environment.GetEnvironmentVariable(
                    "OPSPILOT_TEST_CONNECTION_STRING")))
        {
            Skip =
                "Set OPSPILOT_TEST_CONNECTION_STRING to opt in to PostgreSQL integration verification.";
        }
    }
}

public sealed class PostgresKnowledgePersistenceIntegrationTests
{
    [PostgresVectorIntegrationFact]
    public async Task Persists_reads_and_cosine_sorts_a_1024_dimensional_vector()
    {
        var connectionString =
            Environment.GetEnvironmentVariable(
                "OPSPILOT_TEST_CONNECTION_STRING")!;
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:OpsPilotDb"] = connectionString
            })
            .Build();
        var services = new ServiceCollection();
        services.AddOpsPilotInfrastructure(configuration);

        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider
            .GetRequiredService<OpsPilotDbContext>();

        var documentId = Guid.NewGuid();
        var vectorValues = Enumerable.Range(1, 1024)
            .Select(value => value / 1024f)
            .ToArray();
        var embedding = new Vector(vectorValues);
        var document = new KnowledgeDocument
        {
            Id = documentId,
            Title = "Synthetic persistence check",
            Source = $"integration-test:{documentId:N}",
            ContentHash = new string('a', 64),
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        var chunk = new KnowledgeChunk
        {
            Id = Guid.NewGuid(),
            DocumentId = documentId,
            ChunkIndex = 0,
            Content = "Synthetic vector persistence check.",
            Embedding = embedding,
            EmbeddingModel = "integration-test",
            CreatedAt = DateTimeOffset.UtcNow
        };
        var contrastingChunk = new KnowledgeChunk
        {
            Id = Guid.NewGuid(),
            DocumentId = documentId,
            ChunkIndex = 1,
            Content = "Contrasting synthetic vector.",
            Embedding = new Vector(vectorValues.Select(value => -value).ToArray()),
            EmbeddingModel = "integration-test",
            CreatedAt = DateTimeOffset.UtcNow
        };
        var saved = false;

        try
        {
            context.KnowledgeDocuments.Add(document);
            context.KnowledgeChunks.AddRange(chunk, contrastingChunk);
            await context.SaveChangesAsync();
            saved = true;

            var storedChunk = await context.KnowledgeChunks
                .AsNoTracking()
                .SingleAsync(item => item.Id == chunk.Id);
            Assert.Equal(vectorValues, storedChunk.Embedding.ToArray());

            var nearestChunkId = await context.KnowledgeChunks
                .AsNoTracking()
                .Where(item => item.DocumentId == documentId)
                .OrderBy(item => item.Embedding.CosineDistance(embedding))
                .Select(item => item.Id)
                .FirstAsync();
            Assert.Equal(chunk.Id, nearestChunkId);
        }
        finally
        {
            if (saved)
            {
                var storedDocument = await context.KnowledgeDocuments
                    .SingleOrDefaultAsync(item => item.Id == documentId);
                if (storedDocument is not null)
                {
                    context.KnowledgeDocuments.Remove(storedDocument);
                    await context.SaveChangesAsync();
                }
            }
        }
    }
}
