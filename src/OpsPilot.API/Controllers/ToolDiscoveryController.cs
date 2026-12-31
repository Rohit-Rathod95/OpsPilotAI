using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.AI;
using OpsPilot.AI.Tools;
using OpsPilot.API.Contracts.AI;

namespace OpsPilot.API.Controllers;

[ApiController]
[Route("api/ai/tools")]
public sealed class ToolDiscoveryController : ControllerBase
{
    private readonly InvestigationToolFactory _factory;

    private readonly ToolDiscoveryService _discovery;

    private readonly IWebHostEnvironment _environment;

    public ToolDiscoveryController(
        InvestigationToolFactory factory,
        ToolDiscoveryService discovery,
        IWebHostEnvironment environment)
    {
        _factory = factory;
        _discovery = discovery;
        _environment = environment;
    }

    [HttpGet("definitions")]
    public IActionResult GetDefinitions()
    {
        if (!_environment.IsDevelopment())
            return NotFound();

        var functions = _factory.CreateTools();

        return Ok(functions.Select(function => new
        {
            name = function.Name,
            description = function.Description,
            parameters = function.JsonSchema
        }));
    }

    [HttpPost("discover")]
    public async Task<IActionResult> Discover(
        [FromBody] ChatRequest request,
        CancellationToken cancellationToken)
    {
        if (!_environment.IsDevelopment())
            return NotFound();

        if (string.IsNullOrWhiteSpace(request.Message))
        {
            return BadRequest(
                "Message cannot be empty.");
        }

        var response = await _discovery.DiscoverAsync(
            request.Message,
            cancellationToken);

        var functionCalls = response.Messages
            .SelectMany(message => message.Contents)
            .OfType<FunctionCallContent>()
            .Select(call => new
            {
                callId = call.CallId,
                name = call.Name,
                arguments = call.Arguments
            })
            .ToList();

        return Ok(new
        {
            response = response.Text,
            model = response.ModelId,
            finishReason = response.FinishReason?.ToString(),
            requiresToolExecution = functionCalls.Count > 0,
            functionCalls,
            usage = response.Usage
        });
    }
}