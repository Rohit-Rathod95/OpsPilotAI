using System.Collections.ObjectModel;
using Microsoft.Extensions.AI;

namespace OpsPilot.AI.Investigation;

public sealed record InvestigationExecutionBudget(
    int MaxIterations,
    int MaxToolCalls,
    int MaxLogsPerCall,
    int TimeoutSeconds);

public sealed class InvestigationExecutionContext
{
    private readonly object _sync = new();
    private readonly HashSet<string> _duplicateCallKeys =
        new(StringComparer.Ordinal);
    private readonly List<ToolExecutionRecord> _toolExecutions = [];
    private int _toolCallAttemptCount;
    private int _llmIterationCount;
    private bool _toolCallBudgetExhausted;
    private bool _llmIterationBudgetExhausted;
    private long? _inputTokens;
    private long? _outputTokens;
    private long? _totalTokens;

    public InvestigationExecutionContext(
        Guid investigationId,
        string serviceName,
        DateTimeOffset startedAt,
        InvestigationExecutionBudget budget)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);
        ArgumentNullException.ThrowIfNull(budget);

        InvestigationId = investigationId;
        ServiceName = serviceName;
        StartedAt = startedAt;
        Budget = budget;
    }

    public Guid InvestigationId { get; }
    public string ServiceName { get; }
    public DateTimeOffset StartedAt { get; }
    public InvestigationExecutionBudget Budget { get; }

    public int ToolCallAttemptCount
    {
        get
        {
            lock (_sync)
                return _toolCallAttemptCount;
        }
    }

    public int LlmIterationCount
    {
        get
        {
            lock (_sync)
                return _llmIterationCount;
        }
    }

    public bool ToolCallBudgetExhausted
    {
        get
        {
            lock (_sync)
                return _toolCallBudgetExhausted;
        }
    }

    public bool LlmIterationBudgetExhausted
    {
        get
        {
            lock (_sync)
                return _llmIterationBudgetExhausted;
        }
    }

    public InvestigationUsage? Usage
    {
        get
        {
            lock (_sync)
            {
                return _inputTokens is null &&
                    _outputTokens is null &&
                    _totalTokens is null
                        ? null
                        : new InvestigationUsage(
                            _inputTokens,
                            _outputTokens,
                            _totalTokens);
            }
        }
    }

    public IReadOnlyList<ToolExecutionRecord> ToolExecutions
    {
        get
        {
            lock (_sync)
                return Array.AsReadOnly(_toolExecutions.ToArray());
        }
    }

    public bool TryStartLlmIteration(out int iteration)
    {
        lock (_sync)
        {
            if (_llmIterationCount >= Budget.MaxIterations)
            {
                _llmIterationBudgetExhausted = true;
                iteration = _llmIterationCount;
                return false;
            }

            iteration = ++_llmIterationCount;
            return true;
        }
    }

    public bool TryReserveToolCallBatch(int count)
    {
        if (count < 1)
            throw new ArgumentOutOfRangeException(nameof(count));

        lock (_sync)
        {
            var remaining = Budget.MaxToolCalls - _toolCallAttemptCount;
            if (count > remaining)
            {
                _toolCallAttemptCount = Budget.MaxToolCalls;
                _toolCallBudgetExhausted = true;
                return false;
            }

            _toolCallAttemptCount += count;
            return true;
        }
    }

    public bool TryAddDuplicateCallKey(string key)
    {
        lock (_sync)
            return _duplicateCallKeys.Add(key);
    }

    public void RecordUsage(UsageDetails? usage)
    {
        if (usage is null)
            return;

        lock (_sync)
        {
            _inputTokens = Accumulate(
                _inputTokens,
                usage.InputTokenCount);
            _outputTokens = Accumulate(
                _outputTokens,
                usage.OutputTokenCount);
            _totalTokens = Accumulate(
                _totalTokens,
                usage.TotalTokenCount);
        }
    }

    public ToolExecutionRecord AddToolExecution(
        ToolExecutionRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        var copiedArguments =
            new ReadOnlyDictionary<string, object?>(
                new Dictionary<string, object?>(
                    record.Arguments.ToDictionary(
                        argument => argument.Key,
                        argument => argument.Value,
                        StringComparer.Ordinal),
                    StringComparer.Ordinal));
        var snapshotRecord = record with
        {
            Arguments = copiedArguments
        };

        lock (_sync)
            _toolExecutions.Add(snapshotRecord);

        return snapshotRecord;
    }

    private static long? Accumulate(long? current, long? added)
    {
        return current is null
            ? added
            : added is null
                ? current
                : current.Value + added.Value;
    }
}
