using System.Security.Cryptography;
using System.Text;

namespace OpsPilot.AI.Knowledge;

public static class KnowledgeProcessingFingerprint
{
    public static string Create(
        KnowledgeChunkingOptions options,
        int embeddingDimensions)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        var settings = FormattableString.Invariant(
            $"parser=markdown-headings-v1;chunker=heading-aware-v1;token-estimator=unicode-scalars-four-per-token-v1;target={options.TargetTokens};overlap={options.OverlapTokens};maximum={options.MaxChunkTokens};dimensions={embeddingDimensions}");

        return Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(settings)))
            .ToLowerInvariant();
    }
}
