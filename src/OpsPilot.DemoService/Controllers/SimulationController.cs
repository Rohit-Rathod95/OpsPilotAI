using Microsoft.AspNetCore.Mvc;
using OpsPilot.DemoService.Services;

namespace OpsPilot.DemoService.Controllers;

[ApiController]
[Route("api/simulation")]
public sealed class SimulationController : ControllerBase
{
    private readonly ServiceState _state;
    private readonly IWebHostEnvironment _environment;

    public SimulationController(
        ServiceState state,
        IWebHostEnvironment environment)
    {
        _state = state;
        _environment = environment;
    }

    [HttpPost("database/down")]
    public IActionResult DatabaseDown()
    {
        if (!_environment.IsDevelopment())
        {
            return NotFound();
        }

        bool changed =
            _state.SetDatabaseAvailability(false);

        return Ok(new
        {
            serviceName = "PaymentService",
            databaseStatus = "Unavailable",
            changed
        });
    }

    [HttpPost("database/up")]
    public IActionResult DatabaseUp()
    {
        if (!_environment.IsDevelopment())
        {
            return NotFound();
        }

        bool changed =
            _state.SetDatabaseAvailability(true);

        return Ok(new
        {
            serviceName = "PaymentService",
            databaseStatus = "Available",
            changed
        });
    }
}