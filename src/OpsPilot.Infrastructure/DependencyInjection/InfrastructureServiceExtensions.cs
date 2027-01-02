using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using OpsPilot.AI.Knowledge;
using OpsPilot.Infrastructure.Persistence;

namespace OpsPilot.Infrastructure.DependencyInjection;

public static class InfrastructureServiceExtensions
{
    private const int ConnectionTimeoutSeconds = 10;
    private const int CommandTimeoutSeconds = 15;

    public static IServiceCollection AddOpsPilotInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddDbContext<OpsPilotDbContext>((serviceProvider, options) =>
        {
            var connectionString =
                configuration.GetConnectionString("OpsPilotDb");

            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new DatabaseConfigurationException(
                    "Database connection is not configured. Set " +
                    "ConnectionStrings:OpsPilotDb before requesting " +
                    "database functionality.");
            }

            var connectionStringBuilder =
                CreateConnectionStringBuilder(connectionString, configuration);

            options.UseNpgsql(
                connectionStringBuilder.ConnectionString,
                npgsqlOptions =>
                {
                    npgsqlOptions.UseVector();
                    npgsqlOptions.CommandTimeout(CommandTimeoutSeconds);
                    npgsqlOptions.MigrationsHistoryTable(
                        "__ef_migrations_history",
                        "opspilot");
                });
        });
        services.AddScoped<
            IKnowledgeDocumentStore,
            KnowledgeDocumentStore>();

        return services;
    }

    private static NpgsqlConnectionStringBuilder CreateConnectionStringBuilder(
        string configuredConnectionString, IConfiguration configuration)
    {
        try
        {
            var connectionString = configuredConnectionString;
            if (Uri.TryCreate(
                    configuredConnectionString,
                    UriKind.Absolute,
                    out var connectionUri) &&
                (connectionUri.Scheme.Equals(
                     "postgres",
                     StringComparison.OrdinalIgnoreCase) ||
                 connectionUri.Scheme.Equals(
                     "postgresql",
                     StringComparison.OrdinalIgnoreCase)))
            {
                var userInfo = connectionUri.UserInfo.Split(':', 2);
                var uriBuilder = new NpgsqlConnectionStringBuilder
                {
                    Host = connectionUri.Host,
                    Port = connectionUri.IsDefaultPort
                        ? 5432
                        : connectionUri.Port,
                    Database = Uri.UnescapeDataString(
                        connectionUri.AbsolutePath.TrimStart('/')),
                    Username = Uri.UnescapeDataString(userInfo[0])
                };

                if (userInfo.Length == 2)
                {
                    uriBuilder.Password =
                        Uri.UnescapeDataString(userInfo[1]);
                }

                foreach (var parameter in connectionUri.Query
                             .TrimStart('?')
                             .Split(
                                 '&',
                                 StringSplitOptions.RemoveEmptyEntries))
                {
                    var separatorIndex = parameter.IndexOf('=');
                    if (separatorIndex <= 0)
                    {
                        throw new DatabaseConfigurationException(
                            "The PostgreSQL connection URI contains an " +
                            "invalid query parameter.");
                    }

                    var name = Uri.UnescapeDataString(
                        parameter[..separatorIndex].Replace('+', ' '));
                    var value = Uri.UnescapeDataString(
                        parameter[(separatorIndex + 1)..].Replace('+', ' '));
                    uriBuilder[name] = value;
                }

                connectionString = uriBuilder.ConnectionString;
            }

            var allowUnverifiedTls =
    string.Equals(
        Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT"),
        "Development",
        StringComparison.OrdinalIgnoreCase)
    && bool.TryParse(
        configuration["Database:AllowUnverifiedTls"],
        out var allowed)
    && allowed;

return new NpgsqlConnectionStringBuilder(connectionString)
{
    SslMode = allowUnverifiedTls
        ? SslMode.Require
        : SslMode.VerifyFull,

    Timeout = ConnectionTimeoutSeconds,
    CommandTimeout = CommandTimeoutSeconds
};
        }
        catch (ArgumentException)
        {
            throw new DatabaseConfigurationException(
                "ConnectionStrings:OpsPilotDb must be a valid Npgsql " +
                "connection string or PostgreSQL connection URI.");
        }
        catch (FormatException)
        {
            throw new DatabaseConfigurationException(
                "ConnectionStrings:OpsPilotDb must be a valid Npgsql " +
                "connection string or PostgreSQL connection URI.");
        }
    }
}
