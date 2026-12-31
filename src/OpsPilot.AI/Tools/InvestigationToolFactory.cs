using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OpsPilot.AI.Investigation;

namespace OpsPilot.AI.Tools;

public sealed class InvestigationToolFactory
{
    private readonly InvestigationTools _tools;
    private readonly InvestigationOptions _options;

    public InvestigationToolFactory(
        InvestigationTools tools,
        IOptions<InvestigationOptions> options)
    {
        _tools = tools;
        _options = options.Value;
    }

    public IReadOnlyList<AIFunction> CreateTools()
    {
        var maxLogsPerCall = _options.MaxLogsPerCall;
        return
        [
            AIFunctionFactory.Create(
                _tools.CheckServiceHealthAsync,
                name: "check_service_health",
                description:
                    "Checks the current operational health " +
                    "of a registered service."),

            AIFunctionFactory.Create(
                _tools.GetRecentLogsAsync,
                name: "get_recent_logs",
                description:
                    $"Retrieves recent operational logs from the selected registered service. " +
                    $"The limit must be between 1 and {maxLogsPerCall}."),

            AIFunctionFactory.Create(
                _tools.GetDatabaseStatusAsync,
                name: "get_database_status",
                description:
                    "Retrieves the reported database " +
                    "availability of a registered service.")
        ];
    }
}