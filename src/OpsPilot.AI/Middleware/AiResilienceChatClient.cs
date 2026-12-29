using System.ClientModel;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using OpsPilot.AI.Exceptions;

namespace OpsPilot.AI.Middleware;

public sealed class AiResilienceChatClient
    : DelegatingChatClient
{
    private readonly TimeSpan _timeout;

    public AiResilienceChatClient(
        IChatClient innerClient,
        TimeSpan timeout)
        : base(innerClient)
    {
        _timeout = timeout;
    }

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        using var timeoutCts =
            CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken);

        timeoutCts.CancelAfter(_timeout);

        try
        {
            return await base.GetResponseAsync(
                messages,
                options,
                timeoutCts.Token);
        }
        catch (ClientResultException ex)
        {
            throw TranslateException(ex);
        }
        catch (OperationCanceledException ex)
            when (!cancellationToken.IsCancellationRequested &&
                  timeoutCts.IsCancellationRequested)
        {
            throw new AiProviderException(
                AiProviderError.Timeout,
                "AI generation timed out.",
                innerException: ex);
        }
    }

    public override async IAsyncEnumerable<ChatResponseUpdate>
        GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation]
            CancellationToken cancellationToken = default)
    {
        using var timeoutCts =
            CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken);

        timeoutCts.CancelAfter(_timeout);

        await using var enumerator =
            base.GetStreamingResponseAsync(
                messages,
                options,
                timeoutCts.Token)
            .GetAsyncEnumerator(timeoutCts.Token);

        while (true)
        {
            bool hasNext;

            try
            {
                hasNext = await enumerator.MoveNextAsync();
            }
            catch (ClientResultException ex)
            {
                throw TranslateException(ex);
            }
            catch (OperationCanceledException ex)
                when (!cancellationToken.IsCancellationRequested &&
                      timeoutCts.IsCancellationRequested)
            {
                throw new AiProviderException(
                    AiProviderError.Timeout,
                    "AI streaming timed out.",
                    innerException: ex);
            }

            if (!hasNext)
                break;

            yield return enumerator.Current;
        }
    }

    private static AiProviderException TranslateException(
        ClientResultException exception)
    {
        return exception.Status switch
        {
            429 => new AiProviderException(
                AiProviderError.RateLimited,
                "AI usage limit exceeded. Reduce the request size or try again later.",
                429,
                exception),

            401 or 403 => new AiProviderException(
                AiProviderError.AuthenticationFailed,
                "AI provider authentication failed.",
                exception.Status,
                exception),

            400 => new AiProviderException(
                AiProviderError.InvalidRequest,
                "AI provider rejected the request.",
                400,
                exception),

            503 => new AiProviderException(
                AiProviderError.Unavailable,
                "AI provider is temporarily unavailable.",
                503,
                exception),

            408 or 504 => new AiProviderException(
                AiProviderError.Timeout,
                "AI provider timed out.",
                exception.Status,
                exception),

            _ => new AiProviderException(
                AiProviderError.Unknown,
                "An unexpected AI provider error occurred.",
                exception.Status,
                exception)
        };
    }
}