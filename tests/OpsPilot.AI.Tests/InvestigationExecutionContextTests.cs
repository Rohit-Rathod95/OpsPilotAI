using System.Net;
using System.Text;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OpsPilot.AI.Investigation;
using OpsPilot.AI.Monitoring;
using OpsPilot.AI.Tools;
using Xunit;

namespace OpsPilot.AI.Tests;

public sealed class InvestigationExecutionContextTests
{
    [Fact]
    public async Task Concurrent_tool_calls_do_not_exceed_budget()
    {
        var setup = CreateExecutor(maxToolCalls: 3);
        var context = CreateContext(maxToolCalls: 3);

        var tasks = Enumerable.Range(1, 20)
            .Select(index => setup.Executor.ExecuteAsync(
                context,
                $"call-{index}",
                "get_recent_logs",
                new Dictionary<string, object?>
                {
                    ["serviceName"] = "PaymentService",
                    ["limit"] = index % 5 + 1
                },
                setup.Functions,
                CancellationToken.None));

        await Task.WhenAll(tasks);

        Assert.Equal(3, context.ToolCallAttemptCount);
        Assert.True(context.ToolExecutions.Count <= 3);
        Assert.True(setup.Handler.RequestCount <= 3);
    }

    [Fact]
    public async Task Invalid_request_consumes_budget_before_next_execution()
    {
        var setup = CreateExecutor(maxToolCalls: 1);
        var context = CreateContext(maxToolCalls: 1);

        var rejected = await setup.Executor.ExecuteAsync(
            context,
            "invalid-call",
            "not_allowlisted",
            new Dictionary<string, object?>(),
            setup.Functions,
            CancellationToken.None);
        var next = await setup.Executor.ExecuteAsync(
            context,
            "valid-call",
            "check_service_health",
            new Dictionary<string, object?>
            {
                ["serviceName"] = "PaymentService"
            },
            setup.Functions,
            CancellationToken.None);

        Assert.False(rejected.Record!.Success);
        Assert.True(next.LimitReached);
        Assert.Null(next.Record);
        Assert.Equal(1, context.ToolCallAttemptCount);
        Assert.Equal(0, setup.Handler.RequestCount);
    }

    [Fact]
    public async Task Cancelled_execution_does_not_reach_monitoring()
    {
        var setup = CreateExecutor(maxToolCalls: 1);
        var context = CreateContext(maxToolCalls: 1);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            setup.Executor.ExecuteAsync(
                context,
                "cancelled-call",
                "check_service_health",
                new Dictionary<string, object?>
                {
                    ["serviceName"] = "PaymentService"
                },
                setup.Functions,
                cancellation.Token));

        Assert.Equal(0, context.ToolCallAttemptCount);
        Assert.Equal(0, setup.Handler.RequestCount);
    }

    [Fact]
    public void Batch_reservation_preserves_all_or_nothing_budget_behavior()
    {
        var context = CreateContext(maxToolCalls: 2);

        var reserved = context.TryReserveToolCallBatch(3);

        Assert.False(reserved);
        Assert.Equal(2, context.ToolCallAttemptCount);
        Assert.Empty(context.ToolExecutions);
    }

    [Fact]
    public async Task Separate_contexts_have_independent_budgets_and_duplicates()
    {
        var setup = CreateExecutor(maxToolCalls: 1);
        var first = CreateContext(maxToolCalls: 1);
        var second = CreateContext(maxToolCalls: 1);
        var arguments = new Dictionary<string, object?>
        {
            ["serviceName"] = "PaymentService"
        };

        var firstResult = await setup.Executor.ExecuteAsync(
            first,
            "first-call",
            "check_service_health",
            arguments,
            setup.Functions,
            CancellationToken.None);
        var secondResult = await setup.Executor.ExecuteAsync(
            second,
            "second-call",
            "check_service_health",
            arguments,
            setup.Functions,
            CancellationToken.None);

        Assert.True(firstResult.Record!.Success);
        Assert.True(secondResult.Record!.Success);
        Assert.Equal(1, first.ToolCallAttemptCount);
        Assert.Equal(1, second.ToolCallAttemptCount);
        Assert.Equal(2, setup.Handler.RequestCount);
    }

    [Fact]
    public void Context_records_are_returned_as_safe_snapshots()
    {
        var context = CreateContext(maxToolCalls: 1);
        var arguments = new Dictionary<string, object?>
        {
            ["serviceName"] = "PaymentService"
        };
        context.AddToolExecution(
            new ToolExecutionRecord(
                "call-1",
                "check_service_health",
                arguments,
                false,
                null,
                0,
                DateTimeOffset.UtcNow));

        arguments["serviceName"] = "ChangedAfterRecord";
        var snapshot = Assert.Single(context.ToolExecutions);

        Assert.Equal("PaymentService", snapshot.Arguments["serviceName"]);
        Assert.Throws<NotSupportedException>(() =>
            ((IDictionary<string, object?>)snapshot.Arguments)
                .Add("unexpected", true));
    }

    [Fact]
    public async Task Context_counts_iterations_atomically_and_within_budget()
    {
        var context = CreateContext(
            maxToolCalls: 1,
            maxIterations: 2);

        var results = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(_ => Task.Run(
                () => context.TryStartLlmIteration(out var _iteration))));

        Assert.Equal(2, results.Count(result => result));
        Assert.Equal(2, context.LlmIterationCount);
    }

    private static InvestigationExecutionContext CreateContext(
        int maxToolCalls,
        int maxIterations = 4)
    {
        return new InvestigationExecutionContext(
            Guid.NewGuid(),
            "PaymentService",
            DateTimeOffset.UtcNow,
            new InvestigationExecutionBudget(
                maxIterations,
                maxToolCalls,
                5,
                60));
    }

    private static ExecutorSetup CreateExecutor(int maxToolCalls)
    {
        var options = new InvestigationOptions
        {
            MaxToolCalls = maxToolCalls,
            MaxLogsPerCall = 5
        };
        var registry = new ServiceRegistry();
        var handler = new CountingHttpMessageHandler();
        var tools = new InvestigationTools(
            registry,
            new MonitoringClient(new HttpClient(handler)));
        var factory = new InvestigationToolFactory(
            tools,
            Options.Create(options));
        var validator = new InvestigationArgumentValidator(
            registry,
            Options.Create(options));
        var executor = new InvestigationToolExecutor(
            validator,
            new InvestigationToolResultReader(),
            NullLogger<InvestigationToolExecutor>.Instance);
        var functions = factory.CreateTools().ToDictionary(
            function => function.Name,
            StringComparer.OrdinalIgnoreCase);

        return new ExecutorSetup(executor, functions, handler);
    }

    private sealed record ExecutorSetup(
        InvestigationToolExecutor Executor,
        IReadOnlyDictionary<string, AIFunction> Functions,
        CountingHttpMessageHandler Handler);

    private sealed class CountingHttpMessageHandler : HttpMessageHandler
    {
        private int _requestCount;

        public int RequestCount => Volatile.Read(ref _requestCount);

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requestCount);
            var isLogs = request.RequestUri?.AbsolutePath.EndsWith(
                "/api/logs",
                StringComparison.OrdinalIgnoreCase) == true;
            var body = isLogs
                ? """{"serviceName":"PaymentService","count":1,"logs":[{"id":"00000000-0000-0000-0000-000000000001","timestamp":"2026-01-01T00:00:00Z","level":"Information","serviceName":"PaymentService","eventCode":"SERVICE_STARTED","message":"started","traceId":null}]}"""
                : """{"serviceName":"PaymentService","status":"Healthy","databaseStatus":"Available","timestamp":"2026-01-01T00:00:00Z","uptimeSeconds":10}""";

            return Task.FromResult(
                new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        body,
                        Encoding.UTF8,
                        "application/json")
                });
        }
    }
}
