namespace OpsPilot.AI.Knowledge;

public sealed class KnowledgeChunkingOptions
{
    public const string SectionName = "Knowledge:Chunking";

    public int TargetTokens { get; set; } = 400;

    public int OverlapTokens { get; set; } = 50;

    public int MaxChunkTokens { get; set; } = 600;

    public void Validate()
    {
        if (TargetTokens <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(TargetTokens),
                "TargetTokens must be greater than zero.");
        }

        if (MaxChunkTokens < TargetTokens)
        {
            throw new ArgumentOutOfRangeException(
                nameof(MaxChunkTokens),
                "MaxChunkTokens must be at least TargetTokens.");
        }

        if (OverlapTokens < 0 || OverlapTokens >= TargetTokens)
        {
            throw new ArgumentOutOfRangeException(
                nameof(OverlapTokens),
                "OverlapTokens must be nonnegative and smaller than TargetTokens.");
        }
    }
}
