using System.ComponentModel.DataAnnotations;

namespace OpsPilot.API.Contracts.AI;

public sealed class IncidentAnalysisRequest
{
    [Required]
    [StringLength(4000, MinimumLength = 10)]
    public string Description { get; set; } = string.Empty;
}