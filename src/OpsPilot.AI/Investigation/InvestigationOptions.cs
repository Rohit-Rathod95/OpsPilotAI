namespace OpsPilot.AI.Investigation;

public sealed class InvestigationOptions
{
    public const string SectionName = "Investigation";

    public int MaxIterations { get; init; } = 4;
    public int MaxToolCalls { get; init; } = 6;
    public int MaxLogsPerCall { get; init; } = 5;
    public int TimeoutSeconds { get; init; } = 60;

    public void Validate()
    {
        if (MaxIterations is < 1 or > 20)
            throw new InvalidOperationException(
                "Investigation MaxIterations must be between 1 and 20.");

        if (MaxToolCalls is < 1 or > 100)
            throw new InvalidOperationException(
                "Investigation MaxToolCalls must be between 1 and 100.");

        if (MaxLogsPerCall is < 1 or > 20)
            throw new InvalidOperationException(
                "Investigation MaxLogsPerCall must be between 1 and 20.");

        if (TimeoutSeconds is < 1 or > 300)
            throw new InvalidOperationException(
                "Investigation TimeoutSeconds must be between 1 and 300.");
    }
}
