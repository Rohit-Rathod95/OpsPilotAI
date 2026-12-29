namespace OpsPilot.AI.Analysis;

public sealed class IncidentAnalysis
{
    public string Title { get; set; } = string.Empty;

    public string Severity { get; set; } = string.Empty;

    public string Summary { get; set; } = string.Empty;

    public List<string> PossibleRootCauses { get; set; } = [];

    public List<string> RecommendedActions { get; set; } = [];

    public List<string> MissingInformation { get; set; } = [];
}