using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using OpsPilot.AI.Exceptions;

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