using System.Diagnostics;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpsPilot.AI.Exceptions;
using OpsPilot.AI.Monitoring;
using OpsPilot.AI.Tools;

namespace OpsPilot.AI.Investigation;

public sealed class AutomaticInvestigationService
{
    private static readonly ActivitySource ActivitySource =
        new("OpsPilot.AI");

    private readonly IChatClient _chatClient;
    private readonly InvestigationToolFactory _toolFactory;
    private readonly InvestigationToolExecutor _toolExecutor;
    private readonly ServiceRegistry _registry;
    private readonly InvestigationOptions _options;
    private readonly IConfiguration _configuration;
    private readonly ILogger<AutomaticInvestigationService> _logger;

    public AutomaticInvestigationService(
        IChatClient chatClient,
        InvestigationToolFactory toolFactory,
        InvestigationToolExecutor toolExecutor,
        ServiceRegistry registry,
        IOptions<InvestigationOptions> options,
        IConfiguration configuration,
        ILogger<AutomaticInvestigationService> logger)
    {
        _chatClient = chatClient;
        _toolFactory = toolFactory;
        _toolExecutor = toolExecutor;
        _registry = registry;
        _options = options.Value;
        _configuration = configuration;
        _logger = logger;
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

        var context = new InvestigationExecutionContext(
            investigationId,
            service.Name,
            startedAt,
            new InvestigationExecutionBudget(
                _options.MaxIterations,
                _options.MaxToolCalls,
                _options.MaxLogsPerCall,
                _options.TimeoutSeconds));

        using var activity = ActivitySource.StartActivity(
            "AutomaticInvestigation",
            ActivityKind.Internal);
        activity?.SetTag("investigation.id", investigationId);
        activity?.SetTag("investigation.mode", "automatic");
        activity?.SetTag("service.name", service.Name);

        _logger.LogInformation(
            "Automatic investigation started. " +
            "InvestigationId={InvestigationId}, ServiceName={ServiceName}",
            investigationId,
            service.Name);

        using var timeoutCts =
            CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken);
        timeoutCts.CancelAfter(
            TimeSpan.FromSeconds(_options.TimeoutSeconds));

        var rawFunctions = _toolFactory.CreateTools();
        var rawFunctionLookup = rawFunctions.ToDictionary(
            function => function.Name,
            StringComparer.OrdinalIgnoreCase);
        var guardedFunctions = rawFunctions
            .Select(function => CreateGuardedFunction(
                function,
                context,
                rawFunctionLookup))
            .Cast<AITool>()
            .ToList();

        var messages = new List<ChatMessage>
        {
            new(
                ChatRole.System,
                InvestigationPrompt.Create(_options.MaxLogsPerCall)),
            new(
                ChatRole.User,
                $"Selected service: {service.Name}\n{message}")
        };

        var options = new ChatOptions
        {
            MaxOutputTokens = _configuration.GetValue<int>(
                "AI:MaxOutputTokens",
                512),
            Temperature = 0.1f,
            Tools = guardedFunctions,
            ToolMode = ChatToolMode.Auto,
            AllowMultipleToolCalls = false,
            AdditionalProperties = new AdditionalPropertiesDictionary
            {
                [InvestigationRequestTrackingChatClient
                    .ExecutionContextOptionKey] = context
            }
        };

        try
        {
            var response = await _chatClient.GetResponseAsync(
                messages,
                options,
                timeoutCts.Token);

            var unknownCalls = response.Messages?
                .SelectMany(responseMessage => responseMessage.Contents)
                .OfType<FunctionCallContent>()
                .Where(call => !rawFunctionLookup.ContainsKey(call.Name))
                .ToArray()
                ?? [];

            foreach (var call in unknownCalls)
            {
                var callId = string.IsNullOrWhiteSpace(call.CallId)
                    ? Guid.NewGuid().ToString("N")
                    : call.CallId;
                await _toolExecutor.ExecuteAsync(
                    context,
                    callId,
                    call.Name,
                    call.Arguments,
                    EmptyFunctionLookup,
                    timeoutCts.Token);
            }

            var finalAssistantMessage = response.Messages?
                .LastOrDefault(chatMessage =>
                    chatMessage.Role == ChatRole.Assistant);
            var finalMessageHasFunctionCalls =
                finalAssistantMessage?.Contents
                    .OfType<FunctionCallContent>()
                    .Any() == true;
            var hasFinalResponse =
                !string.IsNullOrWhiteSpace(response.Text);
            var hasSuccessfulEvidence =
                context.ToolExecutions.Any(record => record.Success);
            var iterationLimitStoppedFunctionLoop =
                context.LlmIterationCount >= _options.MaxIterations &&
                finalMessageHasFunctionCalls;
            var limitReached =
                context.ToolCallBudgetExhausted ||
                context.LlmIterationBudgetExhausted ||
                iterationLimitStoppedFunctionLoop;

            var status = limitReached
                ? InvestigationStatus.LimitReached
                : hasSuccessfulEvidence && hasFinalResponse
                    ? InvestigationStatus.Completed
                    : InvestigationStatus.Incomplete;

            var finalText = hasFinalResponse
                ? response.Text
                : status == InvestigationStatus.LimitReached
                    ? "The investigation stopped after reaching an execution limit."
                    : "The investigation ended without sufficient evidence.";
            var reason = status switch
            {
                InvestigationStatus.Completed => null,
                InvestigationStatus.LimitReached when
                    context.ToolCallBudgetExhausted =>
                    "Maximum tool-call limit reached.",
                InvestigationStatus.LimitReached =>
                    "Maximum LLM iteration limit reached.",
                _ when !hasSuccessfulEvidence =>
                    "No successful tool evidence was retrieved.",
                _ => "The model returned no final response."
            };

            return CompleteResult(status, finalText, reason);
        }
        catch (AiProviderException ex)
        {
            _logger.LogWarning(
                "Automatic investigation provider failed. " +
                "InvestigationId={InvestigationId}, Error={Error}",
                investigationId,
                ex.Error);
            return CompleteResult(
                InvestigationStatus.Failed,
                "The AI provider could not complete the investigation.",
                ex.Error.ToString());
        }
        catch (InvestigationRequestLimitException)
        {
            return CompleteResult(
                InvestigationStatus.LimitReached,
                "The investigation stopped after reaching the LLM request limit.",
                "Maximum LLM iteration limit reached.");
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            return CompleteResult(
                InvestigationStatus.Cancelled,
                "The investigation was cancelled.",
                "Cancellation was requested.");
        }
        catch (OperationCanceledException)
        {
            return CompleteResult(
                InvestigationStatus.TimedOut,
                "The investigation timed out before sufficient evidence was completed.",
                "Overall investigation timeout reached.");
        }

        InvestigationResult CompleteResult(
            InvestigationStatus status,
            string response,
            string? reason)
        {
            stopwatch.Stop();
            var records = context.ToolExecutions;
            var successes = records.Count(record => record.Success);
            var failures = records.Count - successes;

            activity?.SetTag("investigation.status", status.ToString());
            activity?.SetTag(
                "investigation.llm_requests",
                context.LlmIterationCount);
            activity?.SetTag(
                "investigation.tool_attempts",
                context.ToolCallAttemptCount);
            activity?.SetTag(
                "investigation.tool_successes",
                successes);
            activity?.SetTag(
                "investigation.tool_failures",
                failures);
            activity?.SetTag(
                "investigation.termination_reason",
                reason);

            _logger.LogInformation(
                "Automatic investigation ended. " +
                "InvestigationId={InvestigationId}, Status={Status}, " +
                "LlmRequests={LlmRequests}, ToolAttempts={ToolAttempts}, " +
                "SuccessfulTools={SuccessfulTools}, FailedTools={FailedTools}, " +
                "DurationMs={DurationMs}, TerminationReason={TerminationReason}, " +
                "InputTokens={InputTokens}, OutputTokens={OutputTokens}, " +
                "TotalTokens={TotalTokens}",
                investigationId,
                status,
                context.LlmIterationCount,
                context.ToolCallAttemptCount,
                successes,
                failures,
                stopwatch.ElapsedMilliseconds,
                reason,
                context.Usage?.InputTokenCount,
                context.Usage?.OutputTokenCount,
                context.Usage?.TotalTokenCount);

            return new InvestigationResult(
                investigationId,
                status,
                service.Name,
                response,
                records,
                context.LlmIterationCount,
                records.Count,
                stopwatch.ElapsedMilliseconds,
                startedAt,
                DateTimeOffset.UtcNow,
                context.Usage,
                reason);
        }
    }

    private GuardedInvestigationAIFunction CreateGuardedFunction(
        AIFunction function,
        InvestigationExecutionContext context,
        IReadOnlyDictionary<string, AIFunction> rawFunctionLookup)
    {
        return new GuardedInvestigationAIFunction(
            function,
            async (callId, arguments, cancellationToken) =>
            {
                var outcome = await _toolExecutor.ExecuteAsync(
                    context,
                    callId,
                    function.Name,
                    arguments,
                    rawFunctionLookup,
                    cancellationToken);
                return outcome.Record?.Result
                    ?? new { error = "Tool-call budget exhausted." };
            });
    }

    private static readonly IReadOnlyDictionary<string, AIFunction>
        EmptyFunctionLookup =
            new Dictionary<string, AIFunction>(
                StringComparer.OrdinalIgnoreCase);
}
