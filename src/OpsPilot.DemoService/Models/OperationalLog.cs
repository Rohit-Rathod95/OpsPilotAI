namespace OpsPilot.DemoService.Models;

public sealed record OperationalLog(
    Guid Id,
    DateTimeOffset Timestamp,
    string Level,
    string ServiceName,
    string EventCode,
    string Message,
    string? TraceId
);