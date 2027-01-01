namespace OpsPilot.AI.Embeddings;

public sealed class EmbeddingRequestException : ArgumentException
{
    public EmbeddingRequestException(string message)
        : base(message)
    {
    }
}

public enum EmbeddingProviderError
{
    MissingCredentials,
    Authentication,
    RateLimited,
    Unavailable,
    Timeout,
    RequestRejected,
    InvalidResponse
}

public sealed class EmbeddingProviderException : Exception
{
    public EmbeddingProviderError Error { get; }

    public int? ProviderStatusCode { get; }

    public EmbeddingProviderException(
        EmbeddingProviderError error,
        string message,
        int? providerStatusCode = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        Error = error;
        ProviderStatusCode = providerStatusCode;
    }
}
