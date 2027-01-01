namespace OpsPilot.AI.Embeddings;

public sealed class EmbeddingOptions
{
    public const string SectionName = "Embeddings";

    public string Provider { get; set; } = "Voyage";
    public string BaseUrl { get; set; } = "https://api.voyageai.com/v1/";
    public string Model { get; set; } = "voyage-4-lite";
    public int Dimensions { get; set; } = 1024;
    public int TimeoutSeconds { get; set; } = 30;
    public int MaxBatchSize { get; set; } = 16;
    public string? ApiKey { get; set; }

    public void Validate()
    {
        if (!string.Equals(Provider, "Voyage", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Embeddings:Provider must be Voyage.");
        }

        if (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out var baseUri)
            || !string.Equals(baseUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(baseUri.Host, "api.voyageai.com", StringComparison.OrdinalIgnoreCase)
            || baseUri.Port != 443
            || !string.Equals(baseUri.AbsolutePath, "/v1/", StringComparison.Ordinal)
            || !string.IsNullOrEmpty(baseUri.UserInfo)
            || !string.IsNullOrEmpty(baseUri.Query)
            || !string.IsNullOrEmpty(baseUri.Fragment))
        {
            throw new InvalidOperationException(
                "Embeddings:BaseUrl must be https://api.voyageai.com/v1/.");
        }

        if (string.IsNullOrWhiteSpace(Model) || Model.Length > 128)
        {
            throw new InvalidOperationException(
                "Embeddings:Model must contain between 1 and 128 characters.");
        }

        if (Dimensions is not (256 or 512 or 1024 or 2048))
        {
            throw new InvalidOperationException(
                "Embeddings:Dimensions must be 256, 512, 1024, or 2048.");
        }

        if (TimeoutSeconds is < 1 or > 300)
        {
            throw new InvalidOperationException(
                "Embeddings:TimeoutSeconds must be between 1 and 300.");
        }

        if (MaxBatchSize is < 1 or > 16)
        {
            throw new InvalidOperationException(
                "Embeddings:MaxBatchSize must be between 1 and 16.");
        }
    }
}
