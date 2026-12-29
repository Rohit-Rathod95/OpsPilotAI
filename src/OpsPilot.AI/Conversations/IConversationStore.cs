namespace OpsPilot.AI.Conversations;

public interface IConversationStore
{
    ConversationSession Create();

    ConversationSession? Get(Guid sessionId);

    bool Delete(Guid sessionId);
}