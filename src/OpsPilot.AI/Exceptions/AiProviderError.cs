namespace OpsPilot.AI.Exceptions;

public enum AiProviderError
{
    RateLimited,
    AuthenticationFailed,
    InvalidRequest,
    Unavailable,
    Timeout,
    Unknown
}