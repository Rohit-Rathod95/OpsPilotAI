using System.Text.Json;
using Microsoft.Extensions.AI;

namespace OpsPilot.AI.Investigation;

internal sealed class GuardedInvestigationAIFunction : AIFunction
{
    private readonly AIFunction _definition;
    private readonly Func<
        string,
        AIFunctionArguments,
        CancellationToken,
        ValueTask<object?>> _invoke;

    public GuardedInvestigationAIFunction(
        AIFunction definition,
        Func<
            string,
            AIFunctionArguments,
            CancellationToken,
            ValueTask<object?>> invoke)
    {
        _definition = definition;
        _invoke = invoke;
    }

    public override string Name => _definition.Name;

    public override string Description =>
        _definition.Description ?? string.Empty;

    public override JsonElement JsonSchema => _definition.JsonSchema;

    public override JsonElement? ReturnJsonSchema =>
        _definition.ReturnJsonSchema;

    public ValueTask<object?> InvokeGuardedAsync(
        string? callId,
        AIFunctionArguments arguments,
        CancellationToken cancellationToken)
    {
        var effectiveCallId = string.IsNullOrWhiteSpace(callId)
            ? Guid.NewGuid().ToString("N")
            : callId;
        return _invoke(
            effectiveCallId,
            arguments,
            cancellationToken);
    }

    protected override ValueTask<object?> InvokeCoreAsync(
        AIFunctionArguments arguments,
        CancellationToken cancellationToken)
    {
        return InvokeGuardedAsync(
            null,
            arguments,
            cancellationToken);
    }
}
