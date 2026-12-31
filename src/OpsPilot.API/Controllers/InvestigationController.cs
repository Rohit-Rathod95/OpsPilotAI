using Microsoft.AspNetCore.Mvc;
using OpsPilot.AI.Investigation;
using OpsPilot.AI.Monitoring;
using OpsPilot.API.Contracts.AI;

namespace OpsPilot.API.Controllers;

[ApiController]
[Route("api/ai/investigations")]
public sealed class InvestigationController : ControllerBase
{
    private readonly InvestigationService _service;
    private readonly ServiceRegistry _registry;
    private readonly IWebHostEnvironment _environment;

    public InvestigationController(
        InvestigationService service,
        ServiceRegistry registry,
        IWebHostEnvironment environment)
    {
        _service = service;
        _registry = registry;
        _environment = environment;
    }

    [HttpPost]
    public async Task<IActionResult> Investigate(
        [FromBody] InvestigationRequest request,
        CancellationToken cancellationToken)
    {
        if (!_environment.IsDevelopment())
            return NotFound();

        if (string.IsNullOrWhiteSpace(request.ServiceName))
            return BadRequest("ServiceName cannot be empty.");

        if (_registry.Find(request.ServiceName) is null)
        {
            return BadRequest(
                "The selected service is not registered.");
        }

        var result = await _service.InvestigateAsync(
            request.ServiceName,
            request.Message,
            cancellationToken);

        return Ok(result);
    }
}
