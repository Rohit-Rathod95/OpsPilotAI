namespace OpsPilot.Infrastructure.DependencyInjection;

public sealed class DatabaseConfigurationException(string message)
    : InvalidOperationException(message)
{
}
