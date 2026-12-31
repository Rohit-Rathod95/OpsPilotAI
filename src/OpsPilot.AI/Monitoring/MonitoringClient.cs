using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace OpsPilot.AI.Monitoring;

public sealed class MonitoringClient
{
    private readonly HttpClient _httpClient;

    public MonitoringClient(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public Task<ToolResult<HealthSnapshot>> GetHealthAsync(
        MonitoredService service,
        CancellationToken cancellationToken = default)
    {
        return GetAsync<HealthSnapshot>(
            service,
            "api/health",
            allowUnhealthyResponse: true,
            cancellationToken);
    }

    public Task<ToolResult<LogSnapshot>> GetLogsAsync(
        MonitoredService service,
        int limit,
        CancellationToken cancellationToken = default)
    {
        limit = Math.Clamp(limit, 1, 20);

        return GetAsync<LogSnapshot>(
            service,
            $"api/logs?limit={limit}",
            allowUnhealthyResponse: false,
            cancellationToken);
    }

    private async Task<ToolResult<T>> GetAsync<T>(
        MonitoredService service,
        string path,
        bool allowUnhealthyResponse,
        CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            var uri = new Uri(service.BaseUrl, path);

            using var response =
                await _httpClient.GetAsync(
                    uri,
                    cancellationToken);

            int statusCode = (int)response.StatusCode;

            bool accepted =
                response.IsSuccessStatusCode ||
                (allowUnhealthyResponse &&
                 response.StatusCode ==
                    HttpStatusCode.ServiceUnavailable);

            if (!accepted)
            {
                return new ToolResult<T>(
                    false,
                    null,
                    $"Monitoring endpoint returned HTTP {statusCode}.",
                    statusCode);
            }

            var data =
                await response.Content.ReadFromJsonAsync<T>(
                    cancellationToken: cancellationToken);

            if (data is null)
            {
                return new ToolResult<T>(
                    false,
                    null,
                    "Monitoring endpoint returned empty data.",
                    statusCode);
            }

            return new ToolResult<T>(
                true,
                data,
                null,
                statusCode);
        }
        catch (HttpRequestException)
        {
            return new ToolResult<T>(
                false,
                null,
                "Monitored service could not be reached.",
                null);
        }
        catch (OperationCanceledException)
            when (!cancellationToken.IsCancellationRequested)
        {
            return new ToolResult<T>(
                false,
                null,
                "Monitoring request timed out.",
                null);
        }
        catch (JsonException)
        {
            return new ToolResult<T>(
                false,
                null,
                "Monitoring endpoint returned invalid JSON.",
                null);
        }
        catch (NotSupportedException)
        {
            return new ToolResult<T>(
                false,
                null,
                "Unsupported monitoring response format.",
                null);
        }
    }
}