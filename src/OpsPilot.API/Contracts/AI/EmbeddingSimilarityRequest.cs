namespace OpsPilot.API.Contracts.AI;

public sealed class EmbeddingSimilarityRequest
{
    public string Query { get; set; } = string.Empty;

    public List<string> Documents { get; set; } = [];
}
