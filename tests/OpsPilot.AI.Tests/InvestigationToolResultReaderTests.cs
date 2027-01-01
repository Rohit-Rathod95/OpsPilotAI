using System.Text.Json;
using OpsPilot.AI.Investigation;
using OpsPilot.AI.Monitoring;
using Xunit;

namespace OpsPilot.AI.Tests;

public sealed class InvestigationToolResultReaderTests
{
    private readonly InvestigationToolResultReader _reader = new();

    [Fact]
    public void Reads_success_from_clr_tool_result()
    {
        var result = _reader.Read(
            new ToolResult<HealthSnapshot>(
                true,
                new HealthSnapshot(
                    "PaymentService",
                    "Healthy",
                    "Available",
                    DateTimeOffset.UtcNow,
                    10),
                null,
                200));

        Assert.True(result.Success);
        Assert.Null(result.Error);
    }

    [Fact]
    public void Reads_failure_and_error_from_clr_tool_result()
    {
        var result = _reader.Read(
            new ToolResult<HealthSnapshot>(
                false,
                null,
                "Monitoring request failed.",
                503));

        Assert.False(result.Success);
        Assert.Equal("Monitoring request failed.", result.Error);
    }

    [Fact]
    public void Reads_success_from_json_tool_result()
    {
        using var document = JsonDocument.Parse(
            """{"success":true,"data":{"status":"Healthy"}}""");

        var result = _reader.Read(document.RootElement);

        Assert.True(result.Success);
        Assert.Null(result.Error);
    }

    [Fact]
    public void Reads_failure_and_error_from_json_tool_result()
    {
        using var document = JsonDocument.Parse(
            """{"success":false,"error":"Unavailable"}""");

        var result = _reader.Read(document.RootElement);

        Assert.False(result.Success);
        Assert.Equal("Unavailable", result.Error);
    }

    [Theory]
    [InlineData("""{"success":"true"}""")]
    [InlineData("""{"data":{}}""")]
    [InlineData("""{"success":true,"Success":false}""")]
    [InlineData("""[]""")]
    [InlineData("""null""")]
    public void Malformed_json_results_are_not_successful(string json)
    {
        using var document = JsonDocument.Parse(json);

        var result = _reader.Read(document.RootElement);

        Assert.False(result.Success);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public void Null_result_is_not_successful()
    {
        var result = _reader.Read(null);

        Assert.False(result.Success);
        Assert.Equal("Tool returned no result.", result.Error);
    }

    [Fact]
    public void Clr_result_with_malformed_success_property_is_not_successful()
    {
        var result = _reader.Read(new { Success = "true" });

        Assert.False(result.Success);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public void Clr_result_with_throwing_success_getter_is_not_successful()
    {
        var result = _reader.Read(new ThrowingToolResult());

        Assert.False(result.Success);
        Assert.NotNull(result.Error);
    }

    private sealed class ThrowingToolResult
    {
        public bool Success => throw new InvalidOperationException();
        public string? Error => null;
    }
}
