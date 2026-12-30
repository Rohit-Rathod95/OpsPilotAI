using Microsoft.AspNetCore.Mvc;
using OpsPilot.DemoService.Services;

namespace OpsPilot.DemoService.Controllers;

[ApiController]
[Route("api/health")]
public sealed class HealthController : ControllerBase
{
    private readonly ServiceState _state;

    public HealthController(ServiceState state)
    {
        _state = state;
    }

    [HttpGet]
    public IActionResult GetHealth()
    {
        var health = _state.GetHealth();

        if (health.Status == "Healthy")
        {
            return Ok(health);
        }

        return StatusCode(
            StatusCodes.Status503ServiceUnavailable,
            health);
    }

    [HttpGet("live")]
    public IActionResult GetLiveness()
    {
        return Ok(new
        {
            status = "Alive",
            timestamp = DateTimeOffset.UtcNow
        });
    }

    [HttpGet("ready")]
    public IActionResult GetReadiness()
    {
        if (!_state.IsDatabaseAvailable)
        {
            return StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                new
                {
                    status = "NotReady",
                    reason = "Database unavailable"
                });
        }

        return Ok(new
        {
            status = "Ready"
        });
    }
}