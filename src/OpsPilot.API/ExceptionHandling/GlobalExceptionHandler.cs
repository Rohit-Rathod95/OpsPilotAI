using System.Data.Common;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OpsPilot.AI.Exceptions;
using OpsPilot.AI.Embeddings;
using OpsPilot.AI.Knowledge;
using OpsPilot.Infrastructure.DependencyInjection;

namespace OpsPilot.API.ExceptionHandling;

public sealed class GlobalExceptionHandler
    : IExceptionHandler
{
    private readonly ILogger<GlobalExceptionHandler> _logger;

    public GlobalExceptionHandler(
        ILogger<GlobalExceptionHandler> logger)
    {
        _logger = logger;
    }

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (httpContext.Response.HasStarted)
            return false;

        var statusCode =
            StatusCodes.Status500InternalServerError;

        var title = "Internal server error";

        var detail =
            "An unexpected error occurred.";

        if (exception is AiProviderException aiException)
        {
            (statusCode, title) = aiException.Error switch
            {
                AiProviderError.RateLimited =>
                    (429, "AI rate limit exceeded"),

                AiProviderError.Unavailable =>
                    (503, "AI provider unavailable"),

                AiProviderError.Timeout =>
                    (504, "AI provider timeout"),

                _ =>
                    (502, "AI provider error")
            };

            detail = aiException.Message;
        }
        else if (exception is EmbeddingProviderException embeddingException)
        {
            (statusCode, title) = embeddingException.Error switch
            {
                EmbeddingProviderError.MissingCredentials =>
                    (503, "Embedding provider not configured"),
                EmbeddingProviderError.RateLimited =>
                    (429, "Embedding provider rate limit exceeded"),
                EmbeddingProviderError.Unavailable =>
                    (503, "Embedding provider unavailable"),
                EmbeddingProviderError.Timeout =>
                    (504, "Embedding provider timeout"),
                _ =>
                    (502, "Embedding provider error")
            };

            detail = embeddingException.Message;
        }
        else if (exception is EmbeddingRequestException requestException)
        {
            statusCode = StatusCodes.Status400BadRequest;
            title = "Invalid embedding request";
            detail = requestException.Message;
        }
        else if (exception is InvalidKnowledgeDocumentException documentException)
        {
            statusCode = documentException.StatusCode;
            title = statusCode == StatusCodes.Status413PayloadTooLarge
                ? "Document too large"
                : "Invalid knowledge document";
            detail = documentException.Message;
        }
        else if (exception is DatabaseConfigurationException)
        {
            statusCode = StatusCodes.Status503ServiceUnavailable;
            title = "Database not configured";
            detail =
                "Configure ConnectionStrings:OpsPilotDb to use database features.";
        }
        else if (exception is DbUpdateException or DbException)
        {
            statusCode = StatusCodes.Status503ServiceUnavailable;
            title = "Knowledge database unavailable";
            detail =
                "The knowledge database operation could not be completed.";
        }
        else if (exception is TimeoutException)
        {
            statusCode = StatusCodes.Status504GatewayTimeout;
            title = "Knowledge database timeout";
            detail = "The knowledge database did not respond in time.";
        }
        else if (exception is BadHttpRequestException badHttpRequest &&
                 badHttpRequest.StatusCode ==
                    StatusCodes.Status413PayloadTooLarge)
        {
            statusCode = StatusCodes.Status413PayloadTooLarge;
            title = "Request body too large";
            detail =
                "The request body exceeds the allowed size for this endpoint.";
        }

        _logger.LogWarning(
            "Request failed. TraceId={TraceId}, " +
            "StatusCode={StatusCode}, ErrorType={ErrorType}",
            httpContext.TraceIdentifier,
            statusCode,
            exception.GetType().Name);

        var problemDetails = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Detail = detail,
            Instance = httpContext.Request.Path
        };

        problemDetails.Extensions["traceId"] =
            httpContext.TraceIdentifier;

        httpContext.Response.StatusCode = statusCode;

        await httpContext.Response.WriteAsJsonAsync(
            problemDetails,
            options: null,
            contentType: "application/problem+json",
            cancellationToken: cancellationToken);

        return true;
    }
}