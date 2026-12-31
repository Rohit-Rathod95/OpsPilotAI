using System.Text.Json.Serialization;

namespace OpsPilot.AI.Investigation;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum InvestigationStatus
{
    Completed,
    Incomplete,
    LimitReached,
    Failed,
    TimedOut,
    Cancelled
}
