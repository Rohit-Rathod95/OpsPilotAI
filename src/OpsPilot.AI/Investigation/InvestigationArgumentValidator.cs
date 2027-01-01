using System.Text.Json;
using Microsoft.Extensions.Options;
using OpsPilot.AI.Monitoring;

namespace OpsPilot.AI.Investigation;

public sealed class InvestigationArgumentValidator
{
    private readonly ServiceRegistry _registry;
    private readonly InvestigationOptions _options;

    public InvestigationArgumentValidator(
        ServiceRegistry registry,
        IOptions<InvestigationOptions> options)
    {
        _registry = registry;
        _options = options.Value;
    }

    public bool TryNormalizeArguments(
        string toolName,
        IDictionary<string, object?>? arguments,
        string selectedServiceName,
        out Dictionary<string, object?>? normalizedArguments,
        out string? error)
    {
        normalizedArguments = null;
        error = null;

        arguments ??= new Dictionary<string, object?>();

        var allowedNames = toolName switch
        {
            "check_service_health" or "get_database_status" =>
                new HashSet<string>(
                    ["serviceName"],
                    StringComparer.OrdinalIgnoreCase),

            "get_recent_logs" =>
                new HashSet<string>(
                    ["serviceName", "limit"],
                    StringComparer.OrdinalIgnoreCase),

            _ => null
        };

        if (allowedNames is null)
        {
            error = "Unknown or unregistered function.";
            return false;
        }

        foreach (var key in arguments.Keys)
        {
            if (!allowedNames.Contains(key))
            {
                error = $"Unsupported argument '{key}'.";
                return false;
            }
        }

        if (!arguments.TryGetValue(
                "serviceName", out var serviceValue))
        {
            error = "Missing required argument 'serviceName'.";
            return false;
        }

        if (!TryNormalizeString(
                serviceValue, out var serviceName))
        {
            error =
                "Argument 'serviceName' must be a non-empty string.";
            return false;
        }

        if (_registry.Find(serviceName) is null)
        {
            error = "Unknown or unregistered service.";
            return false;
        }

        if (!string.Equals(
                serviceName.Trim(),
                selectedServiceName,
                StringComparison.OrdinalIgnoreCase))
        {
            error =
                "The requested service is not selected for this investigation.";
            return false;
        }

        normalizedArguments =
            new Dictionary<string, object?>(
                StringComparer.OrdinalIgnoreCase)
            {
                ["serviceName"] = selectedServiceName
            };

        if (toolName == "get_recent_logs")
        {
            var requestedLimit =
                Math.Min(5, _options.MaxLogsPerCall);

            if (arguments.TryGetValue(
                    "limit", out var limitValue))
            {
                if (!TryNormalizeInt32(
                        limitValue, out requestedLimit))
                {
                    error = "Argument 'limit' must be an integer.";
                    normalizedArguments = null;
                    return false;
                }

                if (requestedLimit < 1 ||
                    requestedLimit > _options.MaxLogsPerCall)
                {
                    error =
                        $"Argument 'limit' must be between 1 and {_options.MaxLogsPerCall}.";

                    normalizedArguments = null;
                    return false;
                }
            }

            normalizedArguments["limit"] = requestedLimit;
        }

        return true;
    }

    private static bool TryNormalizeString(
        object? value,
        out string normalized)
    {
        normalized = value switch
        {
            string text => text,

            JsonElement
            {
                ValueKind: JsonValueKind.String
            } element =>
                element.GetString() ?? string.Empty,

            _ => string.Empty
        };

        return !string.IsNullOrWhiteSpace(normalized);
    }

    private static bool TryNormalizeInt32(
        object? value,
        out int normalized)
    {
        switch (value)
        {
            case int integer:
                normalized = integer;
                return true;

            case long integer when
                integer >= int.MinValue &&
                integer <= int.MaxValue:

                normalized = (int)integer;
                return true;

            case JsonElement
            {
                ValueKind: JsonValueKind.Number
            } element:

                return element.TryGetInt32(out normalized);

            default:
                normalized = default;
                return false;
        }
    }
}