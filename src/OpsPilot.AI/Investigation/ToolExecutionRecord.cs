namespace OpsPilot.AI.Investigation;

public sealed record ToolExecutionRecord(
    string CallId,
    string ToolName,
    IReadOnlyDictionary<string, object?> Arguments,
    bool Success,
    object? Result,
    long DurationMs,
    DateTimeOffset Timestamp,
    string? Error = null);
