using Microsoft.AspNetCore.Mvc;
using OpsPilot.AI.Conversations;
using OpsPilot.API.Contracts.AI;
using System.Text.Json;
using OpsPilot.AI.Exceptions;
using OpsPilot.API.Streaming;

namespace OpsPilot.API.Controllers;

[ApiController]
[Route("api/ai/sessions")]
public sealed class ConversationsController
    : ControllerBase
{
    private readonly ConversationService _service;

    public ConversationsController(
        ConversationService service)
    {
        _service = service;
    }

    [HttpPost]
    public IActionResult CreateSession()
    {
        var session = _service.CreateSession();

        return CreatedAtAction(
            nameof(GetMessages),
            new { id = session.Id },
            new
            {
                sessionId = session.Id,
                createdAt = session.CreatedAt
            });
    }

    [HttpPost("{id:guid}/chat")]
    public async Task<IActionResult> Chat(
        Guid id,
        [FromBody] ChatRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Message))
            return BadRequest("Message cannot be empty.");

        var response = await _service.ChatAsync(
            id,
            request.Message,
            cancellationToken);

        if (response is null)
            return NotFound("Conversation not found.");

        return Ok(new
        {
            sessionId = id,
            response = response.Text,
            model = response.ModelId,
            usage = response.Usage
        });
    }

    [HttpGet("{id:guid}/messages")]
    public async Task<IActionResult> GetMessages(
        Guid id,
        CancellationToken cancellationToken)
    {
        var messages = await _service.GetMessagesAsync(
            id, cancellationToken);

        if (messages is null)
            return NotFound("Conversation not found.");

        return Ok(messages.Select(message => new
        {
            role = message.Role.ToString(),
            content = message.Text
        }));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> DeleteSession(
        Guid id,
        CancellationToken cancellationToken)
    {
        var deleted = await _service.DeleteSessionAsync(
            id, cancellationToken);

        return deleted
            ? NoContent()
            : NotFound("Conversation not found.");
    }
    [HttpPost("{id:guid}/chat/stream")]
public async Task StreamChat(
    Guid id,
    [FromBody] ChatRequest request,
    CancellationToken cancellationToken)
{
    if (string.IsNullOrWhiteSpace(request.Message))
    {
        Response.StatusCode =
            StatusCodes.Status400BadRequest;

        return;
    }

    Response.ContentType = "text/event-stream";

    Response.Headers["Cache-Control"] = "no-cache";

    try
    {
        await foreach (var chunk in
            _service.StreamChatAsync(
                id,
                request.Message,
                cancellationToken))
        {
            var json = JsonSerializer.Serialize(new
            {
                text = chunk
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
    catch (KeyNotFoundException)
        when (!Response.HasStarted)
    {
        Response.ContentType = "application/json";

        Response.StatusCode =
            StatusCodes.Status404NotFound;

        await Response.WriteAsJsonAsync(
            new { message = "Conversation not found." },
            cancellationToken);
    }
    catch (OperationCanceledException)
        when (cancellationToken.IsCancellationRequested)
    {
        // Client disconnected.
        // No additional response is necessary.
    }
    catch (AiProviderException ex)
    when (Response.HasStarted)
{
    await SseWriter.WriteAsync(
        Response,
        "error",
        new
        {
            code = ex.Error.ToString(),
            message = ex.Message
        },
        cancellationToken);
}
}
}