namespace OpsPilot.AI.Exceptions;

public sealed class AiProviderException : Exception
{
    public AiProviderError Error { get; }

    public int? ProviderStatusCode { get; }

    public AiProviderException(
        AiProviderError error,
        string message,
        int? providerStatusCode = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        Error = error;
        ProviderStatusCode = providerStatusCode;
    }
}