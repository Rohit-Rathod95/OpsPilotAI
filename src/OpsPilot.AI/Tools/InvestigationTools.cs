using System.ComponentModel;
using OpsPilot.AI.Monitoring;

namespace OpsPilot.AI.Tools;

public sealed class InvestigationTools
{
    private readonly ServiceRegistry _registry;
    private readonly MonitoringClient _client;

    public InvestigationTools(
        ServiceRegistry registry,
        MonitoringClient client)
    {
        _registry = registry;
        _client = client;
    }

    [Description(
        "Checks the current operational health of a monitored service.")]
    public async Task<ToolResult<HealthSnapshot>>
        CheckServiceHealthAsync(
            [Description("Registered service name")]
            string serviceName,
            CancellationToken cancellationToken = default)
    {
        var service = _registry.Find(serviceName);

        if (service is null)
            return UnknownService<HealthSnapshot>();

        var result = await _client.GetHealthAsync(
            service,
            cancellationToken);

        if (result.Success &&
            !IsValidHealth(result.Data, service))
        {
            return new ToolResult<HealthSnapshot>(
                false,
                null,
                "Invalid service health response.",
                result.HttpStatusCode);
        }

        return result;
    }

    [Description(
        "Retrieves recent structured operational logs from a monitored service.")]
    public async Task<ToolResult<LogSnapshot>>
        GetRecentLogsAsync(
            [Description("Registered service name")]
            string serviceName,

            [Description("Number of logs to retrieve. The active limit is stated in the function description.")]
            int limit = 5,

            CancellationToken cancellationToken = default)
    {
        var service = _registry.Find(serviceName);

        if (service is null)
            return UnknownService<LogSnapshot>();

        if (limit < 1 || limit > 20)
        {
            return new ToolResult<LogSnapshot>(
                false,
                null,
                "Log limit must be between 1 and 20.",
                null);
        }

        var result = await _client.GetLogsAsync(
            service,
            limit,
            cancellationToken);

        if (result.Success &&
            (result.Data is null ||
             !string.Equals(
                 result.Data.ServiceName,
                 service.Name,
                 StringComparison.OrdinalIgnoreCase) ||
             result.Data.Logs is null ||
             result.Data.Count != result.Data.Logs.Count ||
             result.Data.Count > limit))
        {
            return new ToolResult<LogSnapshot>(
                false,
                null,
                "Invalid operational logs response.",
                result.HttpStatusCode);
        }

        return result;
    }

    [Description(
        "Retrieves the reported database availability of a monitored service.")]
    public async Task<ToolResult<DatabaseSnapshot>>
        GetDatabaseStatusAsync(
            [Description("Registered service name")]
            string serviceName,
            CancellationToken cancellationToken = default)
    {
        var health = await CheckServiceHealthAsync(
            serviceName,
            cancellationToken);

        if (!health.Success || health.Data is null)
        {
            return new ToolResult<DatabaseSnapshot>(
                false,
                null,
                health.Error,
                health.HttpStatusCode);
        }

        var database = new DatabaseSnapshot(
            health.Data.ServiceName,
            health.Data.DatabaseStatus,
            health.Data.Timestamp);

        return new ToolResult<DatabaseSnapshot>(
            true,
            database,
            null,
            health.HttpStatusCode);
    }

    private static bool IsValidHealth(
        HealthSnapshot? health,
        MonitoredService service)
    {
        return health is not null &&
            string.Equals(
                health.ServiceName,
                service.Name,
                StringComparison.OrdinalIgnoreCase) &&
            (health.Status is "Healthy" or "Unhealthy") &&
            (health.DatabaseStatus is "Available" or "Unavailable") &&
            health.Timestamp != default &&
            double.IsFinite(health.UptimeSeconds) &&
            health.UptimeSeconds >= 0;
    }

    private static ToolResult<T> UnknownService<T>()
        where T : class
    {
        return new ToolResult<T>(
            false,
            null,
            "Unknown or unregistered service.",
            null);
    }
}