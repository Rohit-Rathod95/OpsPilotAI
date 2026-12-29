using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;

namespace OpsPilot.AI.Analysis;

public sealed class IncidentAnalysisService
{
    private readonly IChatClient _chatClient;
    private readonly IConfiguration _configuration;

    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web);

    private const string SystemPrompt = """
        You are OpsPilot AI, an IT incident analysis assistant.

        Analyze the incident description provided by the user.

        Return only a JSON object with this structure:

        {
            "title": "Short incident title",
            "severity": "Low | Medium | High | Critical",
            "summary": "Brief incident summary",
            "possibleRootCauses": ["Possible cause"],
            "recommendedActions": ["Investigation step"],
            "missingInformation": ["Required evidence"]
        }

        Rules:
        - Choose exactly one severity value.
        - Do not invent logs, metrics or observations.
        - Root causes must be treated as hypotheses.
        - Identify missing evidence.
        - Keep all fields concise.
        - Provide at most three items in each array.
        - Do not include markdown or additional text.
        """;

    public IncidentAnalysisService(
        IChatClient chatClient,
        IConfiguration configuration)
    {
        _chatClient = chatClient;
        _configuration = configuration;
    }

    public async Task<IncidentAnalysis> AnalyzeAsync(
        string description,
        CancellationToken cancellationToken)
    {
        List<ChatMessage> messages =
        [
            new ChatMessage(
                ChatRole.System, SystemPrompt),

            new ChatMessage(
                ChatRole.User, description)
        ];

        var options = new ChatOptions
        {
            MaxOutputTokens =
                _configuration.GetValue<int>(
                    "AI:MaxOutputTokens", 512),

            Temperature = 0.2f,

            ResponseFormat = ChatResponseFormat.Json
        };

        var response = await _chatClient.GetResponseAsync(
            messages,
            options,
            cancellationToken);

        var analysis =
            JsonSerializer.Deserialize<IncidentAnalysis>(
                response.Text,
                JsonOptions);

        if (analysis is null)
        {
            throw new InvalidOperationException(
                "AI returned an empty analysis.");
        }

        ValidateAnalysis(analysis);

        return analysis;
    }

    private static void ValidateAnalysis(
        IncidentAnalysis analysis)
    {
        string[] allowedSeverities =
        [
            "Low",
            "Medium",
            "High",
            "Critical"
        ];

        if (string.IsNullOrWhiteSpace(analysis.Title))
            throw new InvalidOperationException(
                "Incident title is missing.");

        if (!allowedSeverities.Contains(
                analysis.Severity,
                StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "AI returned an invalid severity.");
        }

        if (string.IsNullOrWhiteSpace(analysis.Summary))
            throw new InvalidOperationException(
                "Incident summary is missing.");

        if (analysis.PossibleRootCauses is null ||
            analysis.PossibleRootCauses.Count == 0)
        {
            throw new InvalidOperationException(
                "Possible root causes are missing.");
        }

        if (analysis.RecommendedActions is null ||
            analysis.RecommendedActions.Count == 0)
        {
            throw new InvalidOperationException(
                "Recommended actions are missing.");
        }

        if (analysis.MissingInformation is null)
        {
            throw new InvalidOperationException(
                "Missing information array is invalid.");
        }
    }
}