using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace OpsPilot.AI.Investigation;

public sealed class InvestigationRequestTrackingChatClient
    : DelegatingChatClient
{
    public const string ExecutionContextOptionKey =
        "OpsPilot.Investigation.ExecutionContext";

    public InvestigationRequestTrackingChatClient(
        IChatClient innerClient)
        : base(innerClient)
    {
    }

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var context = GetExecutionContext(options);
        if (context is not null &&
            !context.TryStartLlmIteration(out _))
        {
            throw new InvestigationRequestLimitException();
        }

        var response = await base.GetResponseAsync(
            messages,
            options,
            cancellationToken);

        context?.RecordUsage(response.Usage);
        return response;
    }

    public override async IAsyncEnumerable<ChatResponseUpdate>
        GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation]
            CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var context = GetExecutionContext(options);
        if (context is not null &&
            !context.TryStartLlmIteration(out _))
        {
            throw new InvestigationRequestLimitException();
        }

        await foreach (var update in base.GetStreamingResponseAsync(
            messages,
            options,
            cancellationToken))
        {
            if (context is not null)
            {
                foreach (var content in update.Contents)
                {
                    if (content is UsageContent usage)
                        context.RecordUsage(usage.Details);
                }
            }

            yield return update;
        }
    }

    private static InvestigationExecutionContext? GetExecutionContext(
        ChatOptions? options)
    {
        return options?.AdditionalProperties is { } properties &&
            properties.TryGetValue(
                ExecutionContextOptionKey,
                out var value)
                ? value as InvestigationExecutionContext
                : null;
    }
}

public sealed class InvestigationRequestLimitException : Exception
{
    public InvestigationRequestLimitException()
        : base("The investigation LLM request budget was exhausted.")
    {
    }
}
