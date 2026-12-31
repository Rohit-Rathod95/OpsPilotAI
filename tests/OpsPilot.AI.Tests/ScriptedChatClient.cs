using Microsoft.Extensions.AI;
using System.Runtime.CompilerServices;

namespace OpsPilot.AI.Tests;

internal sealed class ScriptedChatClient : IChatClient
{
    private readonly Queue<Func<int, ChatResponse>> _responses;

    public int RequestCount { get; private set; }
    public List<IReadOnlyList<ChatMessage>> ReceivedMessages { get; } = [];

    public ScriptedChatClient(params Func<int, ChatResponse>[] responses)
    {
        _responses = new Queue<Func<int, ChatResponse>>(responses);
    }

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        RequestCount++;
        cancellationToken.ThrowIfCancellationRequested();
        ReceivedMessages.Add(messages.ToArray());
        await Task.Yield();

        if (_responses.Count == 0)
            throw new InvalidOperationException(
                "No scripted chat response remains.");

        return _responses.Dequeue()(RequestCount);
    }

    public async IAsyncEnumerable<ChatResponseUpdate>
        GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation]
            CancellationToken cancellationToken = default)
    {
        await Task.Yield();
        yield break;
    }

    public object? GetService(
        Type serviceType,
        object? serviceKey = null)
    {
        return serviceType.IsInstanceOfType(this)
            ? this
            : null;
    }

    public void Dispose()
    {
    }
}
