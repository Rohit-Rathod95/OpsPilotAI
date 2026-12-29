using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.AI;
using OpsPilot.API.Contracts.AI;
using System.Text.Json;
using OpsPilot.AI.Exceptions;
using OpsPilot.API.Streaming;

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

    [HttpPost("chat/stream")]
public async Task StreamChat(
    [FromBody] ChatRequest request,
    CancellationToken cancellationToken)
{
    if (string.IsNullOrWhiteSpace(request.Message))
    {
        Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }

    Response.ContentType = "text/event-stream";

    Response.Headers["Cache-Control"] = "no-cache";

    List<ChatMessage> messages =
    [
        new ChatMessage(
            ChatRole.System,
            """
            You are OpsPilot AI, an IT operations assistant.

            Help users investigate application failures,
            databases, networking and server errors.

            Never invent system observations.
            Distinguish facts from assumptions.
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
                "AI:MaxOutputTokens", 512)
    };

    await foreach (var update in
        _chatClient.GetStreamingResponseAsync(
            messages,
            options,
            cancellationToken))
    {
        if (string.IsNullOrEmpty(update.Text))
            continue;

        var json = JsonSerializer.Serialize(new
        {
            text = update.Text
        });

        await Response.WriteAsync(
            $"event: chunk\ndata: {json}\n\n",
            cancellationToken);

        await Response.Body.FlushAsync(
            cancellationToken);
    }

    await Response.WriteAsync(
        "event: done\ndata: {}\n\n",
        cancellationToken);

    await Response.Body.FlushAsync(
        cancellationToken);
}
}