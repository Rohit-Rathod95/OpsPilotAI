namespace OpsPilot.AI.Monitoring;

public sealed record MonitoredService(
    string Name,
    Uri BaseUrl
);