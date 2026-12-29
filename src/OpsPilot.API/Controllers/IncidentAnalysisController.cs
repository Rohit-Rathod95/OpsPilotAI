using Microsoft.AspNetCore.Mvc;
using OpsPilot.AI.Analysis;
using OpsPilot.API.Contracts.AI;

namespace OpsPilot.API.Controllers;

[ApiController]
[Route("api/ai/incidents")]
public sealed class IncidentAnalysisController
    : ControllerBase
{
    private readonly IncidentAnalysisService _service;

    public IncidentAnalysisController(
        IncidentAnalysisService service)
    {
        _service = service;
    }

    [HttpPost("analyze")]
    public async Task<IActionResult> Analyze(
        [FromBody] IncidentAnalysisRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Description))
        {
            return BadRequest(
                "Incident description cannot be empty.");
        }

        var analysis = await _service.AnalyzeAsync(
            request.Description,
            cancellationToken);

        return Ok(analysis);
    }
}