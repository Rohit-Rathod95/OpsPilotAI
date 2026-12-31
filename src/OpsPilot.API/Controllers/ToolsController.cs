using Microsoft.AspNetCore.Mvc;
using OpsPilot.AI.Monitoring;
using OpsPilot.AI.Tools;

namespace OpsPilot.API.Controllers;

[ApiController]
[Route("api/tools")]
public sealed class ToolsController : ControllerBase
{
    private readonly InvestigationTools _tools;
    private readonly ServiceRegistry _registry;
    private readonly IWebHostEnvironment _environment;

    public ToolsController(
        InvestigationTools tools,
        ServiceRegistry registry,
        IWebHostEnvironment environment)
    {
        _tools = tools;
        _registry = registry;
        _environment = environment;
    }

    [HttpGet("services")]
    public IActionResult GetServices()
    {
        if (!_environment.IsDevelopment())
            return NotFound();

        return Ok(_registry.GetServiceNames());
    }

    [HttpGet("health/{serviceName}")]
    public async Task<IActionResult> GetHealth(
        string serviceName,
        CancellationToken cancellationToken)
    {
        if (!_environment.IsDevelopment())
            return NotFound();

        var result = await _tools.CheckServiceHealthAsync(
            serviceName,
            cancellationToken);

        return Ok(result);
    }

    [HttpGet("logs/{serviceName}")]
    public async Task<IActionResult> GetLogs(
        string serviceName,
        [FromQuery] int limit = 5,
        CancellationToken cancellationToken = default)
    {
        if (!_environment.IsDevelopment())
            return NotFound();

        var result = await _tools.GetRecentLogsAsync(
            serviceName,
            limit,
            cancellationToken);

        return Ok(result);
    }

    [HttpGet("database/{serviceName}")]
    public async Task<IActionResult> GetDatabase(
        string serviceName,
        CancellationToken cancellationToken)
    {
        if (!_environment.IsDevelopment())
            return NotFound();

        var result = await _tools.GetDatabaseStatusAsync(
            serviceName,
            cancellationToken);

        return Ok(result);
    }
}