using System.Diagnostics;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using OpsPilot.AI.Exceptions;
using OpsPilot.AI.Monitoring;
using OpsPilot.AI.Tools;

namespace OpsPilot.AI.Investigation;

public sealed class InvestigationService
{
    private static readonly ActivitySource ActivitySource =
        new("OpsPilot.AI");

    private readonly IChatClient _chatClient;
    private readonly InvestigationToolFactory _toolFactory;
    private readonly ServiceRegistry _registry;
    private readonly InvestigationToolExecutor _toolExecutor;
    private readonly ILogger<InvestigationService> _logger;
    private readonly InvestigationOptions _options;
    private readonly IConfiguration _configuration;

    public InvestigationService(
        IChatClient chatClient,
        InvestigationToolFactory toolFactory,
        InvestigationToolExecutor toolExecutor,
        ServiceRegistry registry,
        ILogger<InvestigationService> logger,
        Microsoft.Extensions.Options.IOptions<InvestigationOptions> options,
        IConfiguration configuration)
    {
        _chatClient = chatClient;
        _toolFactory = toolFactory;
        _toolExecutor = toolExecutor;
        _registry = registry;
        _logger = logger;
        _options = options.Value;
        _configuration = configuration;
        _options.Validate();
    }

    public async Task<InvestigationResult> InvestigateAsync(
        string serviceName,
        string message,
        CancellationToken cancellationToken)
    {
        var startedAt = DateTimeOffset.UtcNow;
        var stopwatch = Stopwatch.StartNew();
        var investigationId = Guid.NewGuid();

        var service = _registry.Find(serviceName);
        if (service is null)
        {
            return new InvestigationResult(
                investigationId,
                InvestigationStatus.Failed,
                serviceName,
                "The selected service is not registered.",
                [],
                0,
                0,
                stopwatch.ElapsedMilliseconds,
                startedAt,
                DateTimeOffset.UtcNow,
                Reason: "Unknown or unregistered service.");
        }

        using var activity = ActivitySource.StartActivity(
            "Investigation",
            ActivityKind.Internal);
        activity?.SetTag("investigation.id", investigationId);
        activity?.SetTag("service.name", service.Name);

        _logger.LogInformation(
            "Investigation started. InvestigationId={InvestigationId}, " +
            "ServiceName={ServiceName}",
            investigationId,
            service.Name);

        var context = new InvestigationExecutionContext(
            investigationId,
            service.Name,
            startedAt,
            new InvestigationExecutionBudget(
                _options.MaxIterations,
                _options.MaxToolCalls,
                _options.MaxLogsPerCall,
                _options.TimeoutSeconds));

        using var timeoutCts =
            CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken);
        timeoutCts.CancelAfter(
            TimeSpan.FromSeconds(_options.TimeoutSeconds));

        var functions = _toolFactory.CreateTools();
        var tools = functions.Cast<AITool>().ToList();
        var toolLookup = functions
            .ToDictionary(function => function.Name,
                StringComparer.OrdinalIgnoreCase);

        List<ChatMessage> messages =
        [
            new ChatMessage(
                ChatRole.System,
                InvestigationPrompt.Create(_options.MaxLogsPerCall)),
            new ChatMessage(ChatRole.User, $"Selected service: {service.Name}\n{message}")
        ];

        long? inputTokens = null;
        long? outputTokens = null;
        long? totalTokens = null;

        try
        {
            while (true)
            {
                if (timeoutCts.IsCancellationRequested)
                {
                    if (cancellationToken.IsCancellationRequested)
                        return BuildCancelled();

                    return BuildTimedOut();
                }

                if (!context.TryStartLlmIteration(out var iteration))
                    break;

                _logger.LogInformation(
                    "LLM iteration started. InvestigationId={InvestigationId}, " +
                    "Iteration={Iteration}",
                    investigationId,
                    iteration);

                var options = new ChatOptions
                {
                    MaxOutputTokens =
                        _configuration.GetValue<int>(
                            "AI:MaxOutputTokens",
                            512),
                    Temperature = 0.1f,
                    Tools = tools,
                    ToolMode = ChatToolMode.Auto
                };

                ChatResponse response;
                try
                {
                    response = await _chatClient.GetResponseAsync(
                        messages,
                        options,
                        timeoutCts.Token);
                }
                catch (AiProviderException ex)
                {
                    _logger.LogWarning(
                        "Investigation provider failed. InvestigationId={InvestigationId}, " +
                        "Error={Error}",
                        investigationId,
                        ex.Error);

                    return new InvestigationResult(
                        investigationId,
                        InvestigationStatus.Failed,
                        service.Name,
                        "The AI provider could not complete the investigation.",
                        context.ToolExecutions,
                        context.LlmIterationCount,
                        context.ToolExecutions.Count,
                        stopwatch.ElapsedMilliseconds,
                        startedAt,
                        DateTimeOffset.UtcNow,
                        CreateUsage(inputTokens, outputTokens, totalTokens),
                        Reason: ex.Error.ToString());
                }

                if (response.Usage is not null)
                {
                    inputTokens = AccumulateUsage(
                        inputTokens,
                        response.Usage.InputTokenCount);
                    outputTokens = AccumulateUsage(
                        outputTokens,
                        response.Usage.OutputTokenCount);
                    totalTokens = AccumulateUsage(
                        totalTokens,
                        response.Usage.TotalTokenCount);
                }

                if (response.Messages is not null)
                    messages.AddRange(response.Messages);
                else if (!string.IsNullOrWhiteSpace(response.Text))
                    messages.Add(new ChatMessage(
                        ChatRole.Assistant,
                        response.Text));

                var calls = response.Messages?
                    .SelectMany(message => message.Contents)
                    .OfType<FunctionCallContent>()
                    .ToArray()
                    ?? [];

                if (calls.Length == 0)
                {
                    var hasSuccessfulEvidence =
                        context.ToolExecutions.Any(record => record.Success);
                    var hasFinalResponse =
                        !string.IsNullOrWhiteSpace(response.Text);
                    var status = hasSuccessfulEvidence && hasFinalResponse
                        ? InvestigationStatus.Completed
                        : InvestigationStatus.Incomplete;

                    var finalText = !hasFinalResponse
                        ? "The investigation ended without sufficient evidence."
                        : response.Text;

                    _logger.LogInformation(
                        "Investigation completed. InvestigationId={InvestigationId}, " +
                        "Status={Status}, Iterations={Iterations}, " +
                        "ToolCalls={ToolCalls}",
                        investigationId,
                        status,
                        iteration,
                        context.ToolExecutions.Count);

                    return new InvestigationResult(
                        investigationId,
                        status,
                        service.Name,
                        finalText,
                        context.ToolExecutions,
                        context.LlmIterationCount,
                        context.ToolExecutions.Count,
                        stopwatch.ElapsedMilliseconds,
                        startedAt,
                        DateTimeOffset.UtcNow,
                        CreateUsage(inputTokens, outputTokens, totalTokens),
                        status == InvestigationStatus.Completed
                            ? null
                            : !hasSuccessfulEvidence
                                ? "No successful tool evidence was retrieved."
                                : "The model returned no final response.");
                }

                if (!context.TryReserveToolCallBatch(calls.Length))
                {
                    _logger.LogWarning(
                        "Execution limit reached. InvestigationId={InvestigationId}",
                        investigationId);

                    return new InvestigationResult(
                        investigationId,
                        InvestigationStatus.LimitReached,
                        service.Name,
                        "The investigation stopped because the tool-call budget was exhausted.",
                        context.ToolExecutions,
                        context.LlmIterationCount,
                        context.ToolExecutions.Count,
                        stopwatch.ElapsedMilliseconds,
                        startedAt,
                        DateTimeOffset.UtcNow,
                        CreateUsage(inputTokens, outputTokens, totalTokens),
                        "Maximum tool-call limit reached.");
                }

                var resultContents =
                    new List<FunctionResultContent>();

                foreach (var call in calls)
                {
                    var callId = string.IsNullOrWhiteSpace(call.CallId)
                        ? Guid.NewGuid().ToString("N")
                        : call.CallId;
                    var execution = await _toolExecutor.ExecuteReservedAsync(
                        context,
                        callId,
                        call.Name,
                        call.Arguments,
                        toolLookup,
                        timeoutCts.Token);

                    resultContents.Add(
                        new FunctionResultContent(
                            callId,
                            execution.Result));
                }

                if (resultContents.Count > 0)
                {
                    messages.Add(new ChatMessage(
                        ChatRole.Tool,
                        resultContents.Cast<AIContent>().ToList()));
                }

                if (context.LlmIterationCount == _options.MaxIterations)
                {
                    return new InvestigationResult(
                        investigationId,
                        InvestigationStatus.LimitReached,
                        service.Name,
                        "The investigation stopped after reaching the iteration limit.",
                        context.ToolExecutions,
                        context.LlmIterationCount,
                        context.ToolExecutions.Count,
                        stopwatch.ElapsedMilliseconds,
                        startedAt,
                        DateTimeOffset.UtcNow,
                        CreateUsage(inputTokens, outputTokens, totalTokens),
                        "Maximum LLM iteration limit reached.");
                }
            }

            return BuildLimitReachedFallback();
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            return BuildCancelled();
        }
        catch (OperationCanceledException)
        {
            return BuildTimedOut();
        }

        InvestigationResult BuildTimedOut()
        {
            _logger.LogWarning(
                "Investigation timed out. InvestigationId={InvestigationId}",
                investigationId);
            return new InvestigationResult(
                investigationId,
                InvestigationStatus.TimedOut,
                service.Name,
                "The investigation timed out before sufficient evidence was completed.",
                context.ToolExecutions,
                context.LlmIterationCount,
                context.ToolExecutions.Count,
                stopwatch.ElapsedMilliseconds,
                startedAt,
                DateTimeOffset.UtcNow,
                CreateUsage(inputTokens, outputTokens, totalTokens),
                "Overall investigation timeout reached.");
        }

        InvestigationResult BuildCancelled()
        {
            _logger.LogInformation(
                "Investigation cancelled. InvestigationId={InvestigationId}",
                investigationId);
            return new InvestigationResult(
                investigationId,
                InvestigationStatus.Cancelled,
                service.Name,
                "The investigation was cancelled.",
                context.ToolExecutions,
                context.LlmIterationCount,
                context.ToolExecutions.Count,
                stopwatch.ElapsedMilliseconds,
                startedAt,
                DateTimeOffset.UtcNow,
                CreateUsage(inputTokens, outputTokens, totalTokens),
                "Cancellation was requested.");
        }

        InvestigationResult BuildLimitReachedFallback()
        {
            return new InvestigationResult(
                investigationId,
                InvestigationStatus.LimitReached,
                service.Name,
                "The investigation stopped after reaching the execution limit.",
                context.ToolExecutions,
                context.LlmIterationCount,
                context.ToolExecutions.Count,
                stopwatch.ElapsedMilliseconds,
                startedAt,
                DateTimeOffset.UtcNow,
                CreateUsage(inputTokens, outputTokens, totalTokens),
                "Execution limit reached.");
        }
    }

    private static long? AccumulateUsage(long? current, long? added)
    {
        return current is null
            ? added
            : added is null
                ? current
                : current.Value + added.Value;
    }

    private static InvestigationUsage? CreateUsage(
        long? input,
        long? output,
        long? total)
    {
        if (input is null && output is null && total is null)
            return null;

        return new InvestigationUsage(input, output, total);
    }
}
