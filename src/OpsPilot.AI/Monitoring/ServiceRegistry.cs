namespace OpsPilot.AI.Monitoring;

public sealed class ServiceRegistry
{
    private readonly Dictionary<string, MonitoredService>
        _services = new(StringComparer.OrdinalIgnoreCase)
        {
            ["PaymentService"] = new MonitoredService(
                "PaymentService",
                new Uri("http://localhost:5090/"))
        };

    public MonitoredService? Find(string serviceName)
    {
        if (string.IsNullOrWhiteSpace(serviceName))
            return null;

        return _services.TryGetValue(
            serviceName.Trim(),
            out var service)
            ? service
            : null;
    }

    public IReadOnlyList<string> GetServiceNames()
    {
        return _services.Keys.ToArray();
    }
}