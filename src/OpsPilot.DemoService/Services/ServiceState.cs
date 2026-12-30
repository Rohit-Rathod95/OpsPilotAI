using System.Diagnostics;
using OpsPilot.DemoService.Models;

namespace OpsPilot.DemoService.Services;

public sealed class ServiceState
{
    private readonly Stopwatch _uptime =
        Stopwatch.StartNew();

    private int _databaseAvailable = 1;

    public bool IsDatabaseAvailable =>
        Volatile.Read(ref _databaseAvailable) == 1;

    public ServiceHealth GetHealth()
    {
        bool databaseAvailable = IsDatabaseAvailable;

        return new ServiceHealth
        {
            ServiceName = "PaymentService",

            Status = databaseAvailable
                ? "Healthy"
                : "Unhealthy",

            DatabaseStatus = databaseAvailable
                ? "Available"
                : "Unavailable",

            Timestamp = DateTimeOffset.UtcNow,

            UptimeSeconds = Math.Round(
                _uptime.Elapsed.TotalSeconds, 2)
        };
    }
}