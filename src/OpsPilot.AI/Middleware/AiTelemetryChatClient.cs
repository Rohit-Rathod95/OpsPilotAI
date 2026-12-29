using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace OpsPilot.AI.Middleware;

public sealed class AiTelemetryChatClient
    : DelegatingChatClient
{
    private readonly ILogger<AiTelemetryChatClient> _logger;

    public AiTelemetryChatClient(
        IChatClient innerClient,
        ILogger<AiTelemetryChatClient> logger)
        : base(innerClient)
    {
        _logger = logger;
    }

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var requestId = Guid.NewGuid();

        var stopwatch = Stopwatch.StartNew();

        _logger.LogInformation(
            "AI request started. RequestId={RequestId}, " +
            "MaxOutputTokens={MaxOutputTokens}",
            requestId,
            options?.MaxOutputTokens);

        try
        {
            var response = await base.GetResponseAsync(
                messages,
                options,
                cancellationToken);

            _logger.LogInformation(
                "AI request completed. RequestId={RequestId}, " +
                "Model={Model}, DurationMs={DurationMs}, " +
                "InputTokens={InputTokens}, " +
                "OutputTokens={OutputTokens}, " +
                "TotalTokens={TotalTokens}",
                requestId,
                response.ModelId,
                stopwatch.ElapsedMilliseconds,
                response.Usage?.InputTokenCount,
                response.Usage?.OutputTokenCount,
                response.Usage?.TotalTokenCount);

            return response;
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            _logger.LogInformation(
                "AI request cancelled. RequestId={RequestId}",
                requestId);

            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                "AI request failed. RequestId={RequestId}, " +
                "DurationMs={DurationMs}, ErrorType={ErrorType}",
                requestId,
                stopwatch.ElapsedMilliseconds,
                ex.GetType().Name);

            throw;
        }
        finally
        {
            stopwatch.Stop();
        }
    }

    public override async IAsyncEnumerable<ChatResponseUpdate>
        GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation]
            CancellationToken cancellationToken = default)
    {
        var requestId = Guid.NewGuid();

        var stopwatch = Stopwatch.StartNew();

        int chunkCount = 0;
        long? firstTextMs = null;

        long? inputTokens = null;
        long? outputTokens = null;
        long? totalTokens = null;

        bool completed = false;

        _logger.LogInformation(
            "AI stream started. RequestId={RequestId}, " +
            "MaxOutputTokens={MaxOutputTokens}",
            requestId,
            options?.MaxOutputTokens);

        try
        {
            await foreach (var update in
                base.GetStreamingResponseAsync(
                    messages,
                    options,
                    cancellationToken))
            {
                if (!string.IsNullOrEmpty(update.Text))
                {
                    firstTextMs ??=
                        stopwatch.ElapsedMilliseconds;

                    chunkCount++;
                }

                foreach (var content in update.Contents)
                {
                    if (content is UsageContent usage)
                    {
                        inputTokens =
                            usage.Details.InputTokenCount
                            ?? inputTokens;

                        outputTokens =
                            usage.Details.OutputTokenCount
                            ?? outputTokens;

                        totalTokens =
                            usage.Details.TotalTokenCount
                            ?? totalTokens;
                    }
                }

                yield return update;
            }

            completed = true;
        }
        finally
        {
            stopwatch.Stop();

            string status = completed
                ? "Completed"
                : cancellationToken.IsCancellationRequested
                    ? "Cancelled"
                    : "Incomplete";

            _logger.LogInformation(
                "AI stream ended. RequestId={RequestId}, " +
                "Status={Status}, DurationMs={DurationMs}, " +
                "FirstTextMs={FirstTextMs}, Chunks={Chunks}, " +
                "InputTokens={InputTokens}, " +
                "OutputTokens={OutputTokens}, " +
                "TotalTokens={TotalTokens}",
                requestId,
                status,
                stopwatch.ElapsedMilliseconds,
                firstTextMs,
                chunkCount,
                inputTokens,
                outputTokens,
                totalTokens);
        }
    }
}