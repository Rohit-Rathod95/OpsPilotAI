namespace OpsPilot.AI.Monitoring;

public sealed record HealthSnapshot(
    string ServiceName,
    string Status,
    string DatabaseStatus,
    DateTimeOffset Timestamp,
    double UptimeSeconds
);

public sealed record OperationalLogEntry(
    Guid Id,
    DateTimeOffset Timestamp,
    string Level,
    string ServiceName,
    string EventCode,
    string Message,
    string? TraceId
);

public sealed record LogSnapshot(
    string ServiceName,
    int Count,
    IReadOnlyList<OperationalLogEntry> Logs
);

public sealed record DatabaseSnapshot(
    string ServiceName,
    string Status,
    DateTimeOffset ObservedAt
);

public sealed record ToolResult<T>(
    bool Success,
    T? Data,
    string? Error,
    int? HttpStatusCode
) where T : class;