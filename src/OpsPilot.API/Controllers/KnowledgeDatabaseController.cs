using System.Data.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using OpsPilot.API.Contracts.Knowledge;
using OpsPilot.Infrastructure.Persistence;

namespace OpsPilot.API.Controllers;

[ApiController]
[Route("api/knowledge/database")]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class KnowledgeDatabaseController : ControllerBase
{
    private readonly IWebHostEnvironment _environment;
    private readonly ILogger<KnowledgeDatabaseController> _logger;
    private readonly IServiceProvider _services;

    public KnowledgeDatabaseController(
        IWebHostEnvironment environment,
        ILogger<KnowledgeDatabaseController> logger,
        IServiceProvider services)
    {
        _environment = environment;
        _logger = logger;
        _services = services;
    }

    [HttpGet("status")]
    public async Task<IActionResult> GetStatus(
        CancellationToken cancellationToken)
    {
        if (!_environment.IsDevelopment())
        {
            return NotFound();
        }

        var dbContext = _services.GetRequiredService<OpsPilotDbContext>();
        var connection = dbContext.Database.GetDbConnection();

        try
        {
            await connection.OpenAsync(cancellationToken);

            await using var command = connection.CreateCommand();
            command.CommandTimeout = 5;
            command.CommandText = """
                SELECT
                    EXISTS (
                        SELECT 1
                        FROM pg_extension extension
                        JOIN pg_namespace extension_schema
                            ON extension_schema.oid = extension.extnamespace
                        WHERE extension.extname = 'vector'
                          AND extension_schema.nspname = 'extensions'
                    ),
                    EXISTS (
                        SELECT 1
                        FROM pg_namespace knowledge_schema
                        JOIN pg_class documents
                            ON documents.relnamespace = knowledge_schema.oid
                        JOIN pg_class chunks
                            ON chunks.relnamespace = knowledge_schema.oid
                        WHERE knowledge_schema.nspname = 'opspilot'
                          AND documents.relname = 'knowledge_documents'
                          AND documents.relrowsecurity
                          AND chunks.relname = 'knowledge_chunks'
                          AND chunks.relrowsecurity
                    );
                """;

            await using var reader =
                await command.ExecuteReaderAsync(cancellationToken);
            await reader.ReadAsync(cancellationToken);

            var response = new KnowledgeDatabaseStatusResponse(
                DatabaseConnected: true,
                VectorExtensionAvailable: reader.GetBoolean(0),
                KnowledgeSchemaReady: reader.GetBoolean(1));

            return response.VectorExtensionAvailable &&
                response.KnowledgeSchemaReady
                ? Ok(response)
                : StatusCode(StatusCodes.Status503ServiceUnavailable, response);
        }
        catch (DbException exception)
        {
            _logger.LogWarning(
                "Knowledge database status check failed. " +
                "TraceId={TraceId}, ErrorType={ErrorType}",
                HttpContext.TraceIdentifier,
                exception.GetType().Name);

            return StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                new KnowledgeDatabaseStatusResponse(false, false, false));
        }
        catch (TimeoutException exception)
        {
            _logger.LogWarning(
                "Knowledge database status check timed out. " +
                "TraceId={TraceId}, ErrorType={ErrorType}",
                HttpContext.TraceIdentifier,
                exception.GetType().Name);

            return StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                new KnowledgeDatabaseStatusResponse(false, false, false));
        }
    }
}
