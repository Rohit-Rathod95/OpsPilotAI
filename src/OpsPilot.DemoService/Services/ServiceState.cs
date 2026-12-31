using System.Diagnostics;
using OpsPilot.DemoService.Models;

namespace OpsPilot.DemoService.Services;

public sealed class ServiceState
{
    private readonly Stopwatch _uptime =
        Stopwatch.StartNew();

    private readonly OperationalLogStore _logs;

    private readonly object _stateLock = new();

    private int _databaseAvailable = 1;

    public ServiceState(OperationalLogStore logs)
    {
        _logs = logs;

        _logs.Add(
            "Information",
            "SERVICE_STARTED",
            "PaymentService initialized successfully.");
    }

    public bool IsDatabaseAvailable =>
        Volatile.Read(ref _databaseAvailable) == 1;

    public bool SetDatabaseAvailability(bool available)
    {
        lock (_stateLock)
        {
            int newValue = available ? 1 : 0;

            int previousValue = Interlocked.Exchange(
                ref _databaseAvailable,
                newValue);

            if (previousValue == newValue)
            {
                return false;
            }

            if (available)
            {
                _logs.Add(
                    "Information",
                    "DATABASE_RECOVERED",
                    "Simulated database availability restored.");
            }
            else
            {
                _logs.Add(
                    "Error",
                    "DATABASE_DOWN",
                    "Simulated database became unavailable.");
            }

            return true;
        }
    }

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