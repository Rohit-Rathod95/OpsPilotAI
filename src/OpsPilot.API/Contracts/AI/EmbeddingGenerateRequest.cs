namespace OpsPilot.API.Contracts.AI;

public sealed class EmbeddingGenerateRequest
{
    public List<string> Texts { get; set; } = [];

    public string InputType { get; set; } = "document";
}
