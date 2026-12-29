using System.Text.Json;

namespace OpsPilot.API.Streaming;

public static class SseWriter
{
    public static async Task WriteAsync(
        HttpResponse response,
        string eventName,
        object payload,
        CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(payload);

        await response.WriteAsync(
            $"event: {eventName}\ndata: {json}\n\n",
            cancellationToken);

        await response.Body.FlushAsync(
            cancellationToken);
    }
}