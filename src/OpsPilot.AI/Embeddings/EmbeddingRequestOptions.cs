using Microsoft.Extensions.AI;

namespace OpsPilot.AI.Embeddings;

public static class EmbeddingRequestOptions
{
    private const string InputTypeKey =
        "OpsPilot.AI.Embeddings.InputType";

    public static EmbeddingGenerationOptions Create(
        EmbeddingInputType inputType,
        string model,
        int dimensions)
    {
        if (inputType is not (EmbeddingInputType.Document or EmbeddingInputType.Query))
        {
            throw new ArgumentOutOfRangeException(nameof(inputType));
        }

        return new EmbeddingGenerationOptions
        {
            ModelId = model,
            Dimensions = dimensions,
            AdditionalProperties = new AdditionalPropertiesDictionary
            {
                [InputTypeKey] = inputType
            }
        };
    }

    internal static string? GetProviderInputType(
        EmbeddingGenerationOptions? options)
    {
        if (options?.AdditionalProperties is null
            || !options.AdditionalProperties.TryGetValue(InputTypeKey, out var value))
        {
            return null;
        }

        return value switch
        {
            EmbeddingInputType.Document => "document",
            EmbeddingInputType.Query => "query",
            _ => throw new InvalidOperationException(
                "The embedding input type option is invalid.")
        };
    }
}
