using System.Diagnostics;
using OpsPilot.DemoService.Models;

namespace OpsPilot.DemoService.Services;

public sealed class OperationalLogStore
{
    private const int MaxLogs = 200;

    private readonly Queue<OperationalLog> _logs = new();

    private readonly object _lock = new();

    public void Add(
        string level,
        string eventCode,
        string message)
    {
        var log = new OperationalLog(
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            level,
            "PaymentService",
            eventCode,
            message,
            Activity.Current?.TraceId.ToString()
        );

        lock (_lock)
        {
            _logs.Enqueue(log);

            while (_logs.Count > MaxLogs)
            {
                _logs.Dequeue();
            }
        }
    }

    public IReadOnlyList<OperationalLog> GetRecent(
        int limit = 20)
    {
        limit = Math.Clamp(limit, 1, 100);

        lock (_lock)
        {
            return _logs
                .Reverse()
                .Take(limit)
                .ToArray();
        }
    }
}