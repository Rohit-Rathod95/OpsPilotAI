using System.ComponentModel.DataAnnotations;

namespace OpsPilot.API.Contracts.AI;

public sealed class InvestigationRequest
{
    [Required]
    [StringLength(200, MinimumLength = 1)]
    public string ServiceName { get; set; } = string.Empty;

    [Required]
    [StringLength(4000, MinimumLength = 1)]
    public string Message { get; set; } = string.Empty;
}
