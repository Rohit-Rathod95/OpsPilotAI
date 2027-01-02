namespace OpsPilot.AI.Knowledge;

public sealed class InvalidKnowledgeDocumentException(
    string message,
    int statusCode = 400) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}
