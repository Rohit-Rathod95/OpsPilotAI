namespace OpsPilot.DemoService.Models;

public sealed class ServiceHealth
{
    public string ServiceName { get; init; } = string.Empty;

    public string Status { get; init; } = string.Empty;

    public string DatabaseStatus { get; init; } = string.Empty;

    public DateTimeOffset Timestamp { get; init; }

    public double UptimeSeconds { get; init; }
}