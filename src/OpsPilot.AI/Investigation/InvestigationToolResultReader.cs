using System.Reflection;
using System.Text.Json;

namespace OpsPilot.AI.Investigation;

public sealed record InvestigationToolResultInterpretation(
    bool Success,
    string? Error);

public sealed class InvestigationToolResultReader
{
    public InvestigationToolResultInterpretation Read(object? result)
    {
        if (result is null)
            return InvalidResult("Tool returned no result.");

        if (result is JsonElement json)
        {
            if (json.ValueKind != JsonValueKind.Object ||
                !TryGetPropertyIgnoreCase(json, "success", out var success) ||
                success.ValueKind is not (
                    JsonValueKind.True or JsonValueKind.False))
            {
                return InvalidResult("Tool returned an invalid result.");
            }

            var isSuccessful = success.GetBoolean();
            var error = ReadJsonError(json);
            return isSuccessful
                ? new InvestigationToolResultInterpretation(true, null)
                : new InvestigationToolResultInterpretation(
                    false,
                    error ?? "Tool reported failure.");
        }

        var type = result.GetType();
        var successProperty = type.GetProperty(
            "Success",
            BindingFlags.Instance | BindingFlags.Public);
        if (successProperty?.PropertyType != typeof(bool))
            return InvalidResult("Tool returned an invalid result.");

        bool isSuccess;
        try
        {
            if (successProperty.GetValue(result) is not bool successValue)
                return InvalidResult("Tool returned an invalid result.");

            isSuccess = successValue;
        }
        catch (TargetInvocationException)
        {
            return InvalidResult("Tool returned an invalid result.");
        }

        var errorProperty = type.GetProperty(
            "Error",
            BindingFlags.Instance | BindingFlags.Public);
        string? errorValue = null;
        if (errorProperty?.PropertyType == typeof(string))
        {
            try
            {
                errorValue = errorProperty.GetValue(result) as string;
            }
            catch (TargetInvocationException)
            {
                errorValue = null;
            }
        }

        return isSuccess
            ? new InvestigationToolResultInterpretation(true, null)
            : new InvestigationToolResultInterpretation(
                false,
                errorValue ?? "Tool reported failure.");
    }

    private static InvestigationToolResultInterpretation InvalidResult(
        string error)
    {
        return new InvestigationToolResultInterpretation(false, error);
    }

    private static string? ReadJsonError(JsonElement result)
    {
        return TryGetPropertyIgnoreCase(result, "error", out var error) &&
            error.ValueKind == JsonValueKind.String
                ? error.GetString()
                : null;
    }

    private static bool TryGetPropertyIgnoreCase(
        JsonElement element,
        string propertyName,
        out JsonElement value)
    {
        var found = false;
        value = default;

        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(
                property.Name,
                propertyName,
                StringComparison.OrdinalIgnoreCase))
            {
                if (found)
                {
                    value = default;
                    return false;
                }

                value = property.Value;
                found = true;
            }
        }

        return found;
    }
}
