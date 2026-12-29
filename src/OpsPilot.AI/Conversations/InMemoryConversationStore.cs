using System.Collections.Concurrent;

namespace OpsPilot.AI.Conversations;

public sealed class InMemoryConversationStore
    : IConversationStore
{
    private readonly ConcurrentDictionary<
        Guid, ConversationSession> _sessions = new();

    public ConversationSession Create()
    {
        var session = new ConversationSession();

        if (!_sessions.TryAdd(session.Id, session))
        {
            throw new InvalidOperationException(
                "Unable to create conversation.");
        }

        return session;
    }

    public ConversationSession? Get(Guid sessionId)
    {
        return _sessions.TryGetValue(
            sessionId, out var session)
            ? session
            : null;
    }

    public bool Delete(Guid sessionId)
    {
        return _sessions.TryRemove(
            sessionId, out _);
    }
}