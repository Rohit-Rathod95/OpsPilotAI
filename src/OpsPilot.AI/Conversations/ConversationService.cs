using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;


namespace OpsPilot.AI.Conversations;

public sealed class ConversationService
{
    private readonly IConversationStore _store;
    private readonly IChatClient _chatClient;
    private readonly IConfiguration _configuration;

    private const int MaxHistoryMessages = 20;

    private const string SystemPrompt = """
        You are OpsPilot AI, an IT operations assistant.

        Help users investigate application failures,
        databases, networking and server errors.

        Never invent system observations.
        Distinguish facts from assumptions.
        Provide concise and practical responses.
        """;

    public ConversationService(
        IConversationStore store,
        IChatClient chatClient,
        IConfiguration configuration)
    {
        _store = store;
        _chatClient = chatClient;
        _configuration = configuration;
    }

    public ConversationSession CreateSession()
    {
        return _store.Create();
    }

    public async Task<ChatResponse?> ChatAsync(
        Guid sessionId,
        string message,
        CancellationToken cancellationToken)
    {
        var session = _store.Get(sessionId);

        if (session is null)
            return null;

        await session.Lock.WaitAsync(cancellationToken);

        try
        {
            if (_store.Get(sessionId) != session)
                return null;

            var userMessage = new ChatMessage(
                ChatRole.User, message);

            List<ChatMessage> messages =
            [
                new ChatMessage(
                    ChatRole.System, SystemPrompt)
            ];

            messages.AddRange(
                session.Messages.TakeLast(
                    MaxHistoryMessages));

            messages.Add(userMessage);

            var options = new ChatOptions
            {
                MaxOutputTokens =
                    _configuration.GetValue<int>(
                        "AI:MaxOutputTokens", 2048)
            };

            var response =
                await _chatClient.GetResponseAsync(
                    messages,
                    options,
                    cancellationToken);

            session.Messages.Add(userMessage);

            session.Messages.Add(
                new ChatMessage(
                    ChatRole.Assistant,
                    response.Text));

            if (session.Messages.Count > MaxHistoryMessages)
            {
                session.Messages.RemoveRange(
                    0,
                    session.Messages.Count -
                    MaxHistoryMessages);
            }

            return response;
        }
        finally
        {
            session.Lock.Release();
        }
    }

    public async Task<ChatMessage[]?> GetMessagesAsync(
        Guid sessionId,
        CancellationToken cancellationToken)
    {
        var session = _store.Get(sessionId);

        if (session is null)
            return null;

        await session.Lock.WaitAsync(cancellationToken);

        try
        {
            if (_store.Get(sessionId) != session)
                return null;

            return session.Messages.ToArray();
        }
        finally
        {
            session.Lock.Release();
        }
    }

    public async Task<bool> DeleteSessionAsync(
        Guid sessionId,
        CancellationToken cancellationToken)
    {
        var session = _store.Get(sessionId);

        if (session is null)
            return false;

        await session.Lock.WaitAsync(cancellationToken);

        try
        {
            return _store.Delete(sessionId);
        }
        finally
        {
            session.Lock.Release();
        }
    }
}