using System.ClientModel;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenAI;
using OpsPilot.AI.Conversations;
using OpsPilot.AI.Analysis;
using Microsoft.Extensions.Logging;
using OpsPilot.AI.Middleware;
using OpsPilot.AI.Monitoring;
using OpsPilot.AI.Tools;

namespace OpsPilot.AI.Providers;

public static class AiServiceCollectionExtensions
{
    public static IServiceCollection AddOpsPilotAI(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var apiKey = configuration["AI:ApiKey"];
        var baseUrl = configuration["AI:BaseUrl"];
        var model = configuration["AI:Model"];

        if (string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException(
                "AI API key is missing.");

        if (string.IsNullOrWhiteSpace(baseUrl))
            throw new InvalidOperationException(
                "AI Base URL is missing.");

        if (string.IsNullOrWhiteSpace(model))
            throw new InvalidOperationException(
                "AI model is missing.");

        var openAIClient = new OpenAIClient(
            new ApiKeyCredential(apiKey),
            new OpenAIClientOptions
            {
                Endpoint = new Uri(baseUrl)
            });

        IChatClient chatClient = openAIClient
    .GetChatClient(model)
    .AsIChatClient();

var timeoutSeconds =
    configuration.GetValue<int>(
        "AI:TimeoutSeconds", 30);

services.AddChatClient(chatClient)
    .Use((innerClient, serviceProvider) =>
        new AiTelemetryChatClient(
            innerClient,
            serviceProvider.GetRequiredService<
                ILogger<AiTelemetryChatClient>>()))
    .Use((innerClient, _) =>
        new AiResilienceChatClient(
            innerClient,
            TimeSpan.FromSeconds(timeoutSeconds)));

services.AddScoped<ConversationService>();
services.AddScoped<IncidentAnalysisService>();
services.AddSingleton<IConversationStore, InMemoryConversationStore>();


services.AddSingleton<ServiceRegistry>();

services.AddHttpClient<MonitoringClient>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(5);

    client.MaxResponseContentBufferSize = 256 * 1024;
})
.ConfigurePrimaryHttpMessageHandler(() =>
    new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseProxy = false
    });

services.AddScoped<InvestigationTools>();

        return services;
    }
}