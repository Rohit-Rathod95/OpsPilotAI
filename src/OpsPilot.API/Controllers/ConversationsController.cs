using Microsoft.AspNetCore.Mvc;
using OpsPilot.AI.Conversations;
using OpsPilot.API.Contracts.AI;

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
}