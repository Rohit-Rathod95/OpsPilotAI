using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;

namespace OpsPilot.AI.Tools;

public sealed class ToolDiscoveryService
{
    private readonly IChatClient _chatClient;

    private readonly InvestigationToolFactory _factory;

    private readonly IConfiguration _configuration;

    public ToolDiscoveryService(
        IChatClient chatClient,
        InvestigationToolFactory factory,
        IConfiguration configuration)
    {
        _chatClient = chatClient;
        _factory = factory;
        _configuration = configuration;
    }

    public async Task<ChatResponse> DiscoverAsync(
        string message,
        CancellationToken cancellationToken)
    {
        var functions = _factory.CreateTools();

        List<ChatMessage> messages =
        [
            new ChatMessage(
                ChatRole.System,
                """
                You are OpsPilot AI, an IT operations assistant.

                Available monitored service: PaymentService.

                Use the provided tools when the user requests
                current operational information.

                Never invent service health, database status
                or operational logs.

                Only request tools for registered services.

                For general conceptual questions, answer directly.

                Keep responses concise.
                """),

            new ChatMessage(
                ChatRole.User,
                message)
        ];

        var options = new ChatOptions
        {
            MaxOutputTokens =
                _configuration.GetValue<int>(
                    "AI:MaxOutputTokens", 512),

            Temperature = 0.1f,

            Tools = functions
                .Cast<AITool>()
                .ToList(),

            ToolMode = ChatToolMode.Auto
        };

        return await _chatClient.GetResponseAsync(
            messages,
            options,
            cancellationToken);
    }
}