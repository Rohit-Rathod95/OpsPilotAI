using Microsoft.Extensions.AI;

namespace OpsPilot.AI.Conversations;

public sealed class ConversationSession
{
    public Guid Id { get; } = Guid.NewGuid();

    public DateTimeOffset CreatedAt { get; }
        = DateTimeOffset.UtcNow;

    internal List<ChatMessage> Messages { get; } = [];

    internal SemaphoreSlim Lock { get; } = new(1, 1);
}