using Microsoft.AspNetCore.Mvc;
using OpsPilot.DemoService.Services;

namespace OpsPilot.DemoService.Controllers;

[ApiController]
[Route("api/logs")]
public sealed class LogsController : ControllerBase
{
    private readonly OperationalLogStore _logs;
    private readonly IWebHostEnvironment _environment;

    public LogsController(
        OperationalLogStore logs,
        IWebHostEnvironment environment)
    {
        _logs = logs;
        _environment = environment;
    }

    [HttpGet]
    public IActionResult GetRecentLogs(
        [FromQuery] int limit = 20)
    {
        if (!_environment.IsDevelopment())
        {
            return NotFound();
        }

        if (limit < 1 || limit > 100)
        {
            return BadRequest(
                "Limit must be between 1 and 100.");
        }

        var logs = _logs.GetRecent(limit);

        return Ok(new
        {
            serviceName = "PaymentService",
            count = logs.Count,
            logs
        });
    }
}