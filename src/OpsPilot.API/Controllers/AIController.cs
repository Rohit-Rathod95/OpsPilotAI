using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.AI;
using OpsPilot.API.Contracts.AI;

namespace OpsPilot.API.Controllers;

[ApiController]
[Route("api/ai")]
public class AIController : ControllerBase
{
    private readonly IChatClient _chatClient;
    private readonly IConfiguration _configuration;

    public AIController(
        IChatClient chatClient,
        IConfiguration configuration)
    {
        _chatClient = chatClient;
        _configuration = configuration;
    }

    [HttpPost("chat")]
    public async Task<IActionResult> Chat(
        [FromBody] ChatRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Message))
            return BadRequest("Message cannot be empty.");

        List<ChatMessage> messages =
        [
            new ChatMessage(
                ChatRole.System,
                """
                You are OpsPilot AI, an IT operations assistant.

                Help users understand application failures,
                server errors, databases, networking and logs.

                Do not invent system observations.
                Clearly distinguish facts from assumptions.
                Provide concise and practical responses.
                """),

            new ChatMessage(
                ChatRole.User,
                request.Message)
        ];

        var options = new ChatOptions
        {
            MaxOutputTokens =
                _configuration.GetValue<int>(
                    "AI:MaxOutputTokens", 2048)
        };

        var response = await _chatClient.GetResponseAsync(
            messages,
            options,
            cancellationToken);

        return Ok(new
        {
            response = response.Text,
            model = response.ModelId,
            usage = response.Usage
        });
    }
}