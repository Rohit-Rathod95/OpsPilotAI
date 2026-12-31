namespace OpsPilot.AI.Investigation;

public sealed record InvestigationResult(
    Guid InvestigationId,
    InvestigationStatus Status,
    string ServiceName,
    string Response,
    IReadOnlyList<ToolExecutionRecord> ToolExecutions,
    int Iterations,
    int TotalToolCalls,
    long DurationMs,
    DateTimeOffset StartedAt,
    DateTimeOffset CompletedAt,
    InvestigationUsage? Usage = null,
    string? Reason = null);

public sealed record InvestigationUsage(
    long? InputTokenCount,
    long? OutputTokenCount,
    long? TotalTokenCount);
