using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace OpsPilot.AI.Investigation;

public sealed record InvestigationToolExecutionOutcome(
    ToolExecutionRecord? Record,
    bool LimitReached);

public sealed class InvestigationToolExecutor
{
    private static readonly ActivitySource ActivitySource =
        new("OpsPilot.AI");

    private static readonly HashSet<string> AllowedFunctionNames =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "check_service_health",
            "get_recent_logs",
            "get_database_status"
        };

    private readonly InvestigationArgumentValidator _argumentValidator;
    private readonly InvestigationToolResultReader _resultReader;
    private readonly ILogger<InvestigationToolExecutor> _logger;

    public InvestigationToolExecutor(
        InvestigationArgumentValidator argumentValidator,
        InvestigationToolResultReader resultReader,
        ILogger<InvestigationToolExecutor> logger)
    {
        _argumentValidator = argumentValidator;
        _resultReader = resultReader;
        _logger = logger;
    }

    public async Task<InvestigationToolExecutionOutcome> ExecuteAsync(
        InvestigationExecutionContext context,
        string callId,
        string toolName,
        IDictionary<string, object?>? arguments,
        IReadOnlyDictionary<string, AIFunction> allowlistedFunctions,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        cancellationToken.ThrowIfCancellationRequested();
        if (!context.TryReserveToolCallBatch(1))
        {
            LogFailure(context, toolName, callId);
            return new InvestigationToolExecutionOutcome(null, true);
        }

        var record = await ExecuteReservedAsync(
            context,
            callId,
            toolName,
            arguments,
            allowlistedFunctions,
            cancellationToken);

        return new InvestigationToolExecutionOutcome(record, false);
    }

    internal async Task<ToolExecutionRecord> ExecuteReservedAsync(
        InvestigationExecutionContext context,
        string callId,
        string toolName,
        IDictionary<string, object?>? arguments,
        IReadOnlyDictionary<string, AIFunction> allowlistedFunctions,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var stopwatch = Stopwatch.StartNew();
        IReadOnlyDictionary<string, object?> recordedArguments =
            CopyArguments(arguments);
        object? result;
        var success = false;
        string? error = null;

        _logger.LogInformation(
            "Tool requested. InvestigationId={InvestigationId}, " +
            "ToolName={ToolName}, CallId={CallId}, Iteration={Iteration}, " +
            "ArgumentTypes={ArgumentTypes}",
            context.InvestigationId,
            toolName,
            callId,
            context.LlmIterationCount,
            GetArgumentTypeNames(arguments));

        if (!AllowedFunctionNames.Contains(toolName) ||
            !allowlistedFunctions.TryGetValue(toolName, out var function))
        {
            error = "Unknown or unregistered function.";
            result = new { error };
        }
        else if (!_argumentValidator.TryNormalizeArguments(
            toolName,
            arguments,
            context.ServiceName,
            out var normalizedArguments,
            out error) ||
            normalizedArguments is null)
        {
            result = new { error };
        }
        else if (!context.TryAddDuplicateCallKey(
            CreateCallKey(toolName, normalizedArguments)))
        {
            error = "Repeated identical tool request was suppressed.";
            result = new { error };
        }
        else
        {
            recordedArguments = normalizedArguments;
            try
            {
                using var activity = ActivitySource.StartActivity(
                    $"Tool.{toolName}",
                    ActivityKind.Internal);
                activity?.SetTag("investigation.id", context.InvestigationId);
                activity?.SetTag("tool.name", toolName);
                activity?.SetTag("tool.call_id", callId);

                result = await function.InvokeAsync(
                    new AIFunctionArguments(normalizedArguments),
                    cancellationToken);

                var interpretation = _resultReader.Read(result);
                success = interpretation.Success;
                error = interpretation.Error;
            }
            catch (OperationCanceledException)
            {
                error = "Tool execution was cancelled.";
                result = new { error };
                var cancelledRecord =
                    context.AddToolExecution(CreateRecord());
                LogFailure(context, toolName, callId);
                throw;
            }
            catch (Exception)
            {
                error = "Tool execution failed.";
                result = new { error };
            }
        }

        var record = context.AddToolExecution(CreateRecord());

        if (success)
        {
            _logger.LogInformation(
                "Tool execution completed. InvestigationId={InvestigationId}, " +
                "ToolName={ToolName}, CallId={CallId}, Success=true, " +
                "DurationMs={DurationMs}",
                context.InvestigationId,
                toolName,
                callId,
                record.DurationMs);
        }
        else
        {
            LogFailure(context, toolName, callId);
        }

        return record;

        ToolExecutionRecord CreateRecord()
        {
            stopwatch.Stop();
            return new ToolExecutionRecord(
                callId,
                toolName,
                recordedArguments,
                success,
                result,
                stopwatch.ElapsedMilliseconds,
                DateTimeOffset.UtcNow,
                error);
        }
    }

    private static IReadOnlyDictionary<string, object?> CopyArguments(
        IDictionary<string, object?>? arguments)
    {
        if (arguments is null)
            return new Dictionary<string, object?>();

        var copy = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var argument in arguments)
            copy[argument.Key] = argument.Value;
        return copy;
    }

    private static string CreateCallKey(
        string toolName,
        IReadOnlyDictionary<string, object?> arguments)
    {
        var canonicalArguments = arguments
            .OrderBy(argument => argument.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                argument => argument.Key,
                argument => argument.Value,
                StringComparer.OrdinalIgnoreCase);

        return $"{toolName.ToUpperInvariant()}|{JsonSerializer.Serialize(canonicalArguments)}";
    }

    private static string GetArgumentTypeNames(
        IDictionary<string, object?>? arguments)
    {
        return arguments is null
            ? string.Empty
            : string.Join(
                ",",
                arguments.Select(argument =>
                    $"{argument.Key}:{argument.Value?.GetType().Name ?? "null"}"));
    }

    private void LogFailure(
        InvestigationExecutionContext context,
        string toolName,
        string callId)
    {
        _logger.LogWarning(
            "Tool execution failed. InvestigationId={InvestigationId}, " +
            "ToolName={ToolName}, CallId={CallId}",
            context.InvestigationId,
            toolName,
            callId);
    }
}
