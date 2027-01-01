using System.Collections.Concurrent;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OpsPilot.AI.Exceptions;
using OpsPilot.AI.Investigation;
using OpsPilot.AI.Middleware;
using OpsPilot.AI.Monitoring;
using OpsPilot.AI.Providers;
using OpsPilot.AI.Tools;
using OpsPilot.API.Contracts.AI;
using OpsPilot.API.Controllers;
using Xunit;

namespace OpsPilot.AI.Tests;

public sealed class AutomaticInvestigationServiceTests
{
    [Fact]
    public async Task Automatic_pipeline_executes_health_tool_and_returns_final_response()
    {
        var fixture = CreateFixture(
            _ => CallResponse(
                "health-call",
                "check_service_health",
                JsonArguments("""{"serviceName":"PaymentService"}""")),
            _ => WithUsage(TextResponse("Payments are healthy."), 7, 3, 10));

        var result = await fixture.Service.InvestigateAsync(
            "PaymentService",
            "Investigate the service.",
            CancellationToken.None);

        Assert.Equal(InvestigationStatus.Completed, result.Status);
        Assert.Equal("Payments are healthy.", result.Response);
        Assert.Equal(2, result.Iterations);
        Assert.Equal(1, result.TotalToolCalls);
        Assert.True(Assert.Single(result.ToolExecutions).Success);
        Assert.Equal("health-call", result.ToolExecutions[0].CallId);
        Assert.Equal(1, fixture.Handler.RequestCount);
        Assert.Equal(2, fixture.ChatClient.RequestCount);
        Assert.Equal(
            2,
            fixture.TelemetryLogger.Messages.Count(message =>
                message.StartsWith(
                    "AI request started.",
                    StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Multiple_tool_calls_are_processed_sequentially_before_final_response()
    {
        var fixture = CreateFixtureWithHandler(
            20,
            _ => MultipleCallsResponse(),
            _ => TextResponse("Health and logs were reviewed."));

        var result = await fixture.Service.InvestigateAsync(
            "PaymentService",
            "Review health and recent logs.",
            CancellationToken.None);

        Assert.Equal(InvestigationStatus.Completed, result.Status);
        Assert.Equal(2, result.ToolExecutions.Count);
        Assert.All(result.ToolExecutions, record => Assert.True(record.Success));
        Assert.Equal(2, fixture.Handler.RequestCount);
        Assert.Equal(1, fixture.Handler.MaximumConcurrentRequests);
        Assert.Contains(
            fixture.ChatClient.ReceivedMessages[1]
                .SelectMany(message => message.Contents)
                .OfType<FunctionResultContent>(),
            resultContent => resultContent.CallId == "health-call");
        Assert.Contains(
            fixture.ChatClient.ReceivedMessages[1]
                .SelectMany(message => message.Contents)
                .OfType<FunctionResultContent>(),
            resultContent => resultContent.CallId == "logs-call");
    }

    [Fact]
    public async Task Provider_style_json_arguments_are_normalized_before_tool_invocation()
    {
        var arguments = JsonArguments(
            """{"serviceName":"PaymentService","limit":3}""");
        Assert.IsType<JsonElement>(arguments["serviceName"]);
        Assert.IsType<JsonElement>(arguments["limit"]);
        var fixture = CreateFixture(
            _ => CallResponse(
                "logs-call",
                "get_recent_logs",
                arguments),
            _ => TextResponse("Three-or-fewer log entries were reviewed."));

        var result = await fixture.Service.InvestigateAsync(
            "PaymentService",
            "Review recent logs.",
            CancellationToken.None);

        var record = Assert.Single(result.ToolExecutions);
        Assert.True(record.Success);
        Assert.Equal("PaymentService", record.Arguments["serviceName"]);
        Assert.Equal(3, record.Arguments["limit"]);
        Assert.Contains("limit=3", fixture.Handler.LastPathAndQuery);
    }

    [Fact]
    public async Task Invalid_argument_does_not_reach_monitoring_client()
    {
        var fixture = CreateFixture(
            _ => CallResponse(
                "invalid-call",
                "check_service_health",
                new Dictionary<string, object?>
                {
                    ["serviceName"] = new { unexpected = "object" }
                }),
            _ => TextResponse("The malformed request was rejected."));

        var result = await fixture.Service.InvestigateAsync(
            "PaymentService",
            "Check service health.",
            CancellationToken.None);

        Assert.Equal(InvestigationStatus.Incomplete, result.Status);
        Assert.False(Assert.Single(result.ToolExecutions).Success);
        Assert.Equal(0, fixture.Handler.RequestCount);
    }

    [Fact]
    public async Task Unknown_function_is_counted_and_never_invoked()
    {
        var fixture = CreateFixture(
            _ => CallResponse(
                "unknown-call",
                "run_shell_command",
                new Dictionary<string, object?>()),
            _ => TextResponse("Unknown function rejected."));

        var result = await fixture.Service.InvestigateAsync(
            "PaymentService",
            "Investigate the service.",
            CancellationToken.None);

        var record = Assert.Single(result.ToolExecutions);
        Assert.Equal("run_shell_command", record.ToolName);
        Assert.False(record.Success);
        Assert.Equal(1, fixture.ChatClient.RequestCount);
        Assert.Equal(0, fixture.Handler.RequestCount);
    }

    [Fact]
    public async Task Cross_service_function_arguments_are_rejected()
    {
        var fixture = CreateFixture(
            _ => CallResponse(
                "cross-service-call",
                "check_service_health",
                JsonArguments("""{"serviceName":"OtherService"}""")),
            _ => TextResponse("Cross-service request rejected."));

        var result = await fixture.Service.InvestigateAsync(
            "PaymentService",
            "Check service health.",
            CancellationToken.None);

        Assert.False(Assert.Single(result.ToolExecutions).Success);
        Assert.Equal(0, fixture.Handler.RequestCount);
    }

    [Fact]
    public async Task Duplicate_calls_are_suppressed_after_argument_normalization()
    {
        var fixture = CreateFixture(
            _ => CallResponse(
                "first-call",
                "check_service_health",
                new Dictionary<string, object?>
                {
                    ["serviceName"] = "PaymentService"
                }),
            _ => CallResponse(
                "duplicate-call",
                "check_service_health",
                JsonArguments("""{"serviceName":"PaymentService"}""")),
            _ => TextResponse("Repeated request was suppressed."));

        var result = await fixture.Service.InvestigateAsync(
            "PaymentService",
            "Check health.",
            CancellationToken.None);

        Assert.Equal(2, result.ToolExecutions.Count);
        Assert.True(result.ToolExecutions[0].Success);
        Assert.False(result.ToolExecutions[1].Success);
        Assert.Contains(
            "Repeated identical",
            result.ToolExecutions[1].Error);
        Assert.Equal(1, fixture.Handler.RequestCount);
    }

    [Fact]
    public async Task Tool_budget_rejects_excess_calls_without_monitoring_execution()
    {
        var fixture = CreateFixtureWithOptions(
            new InvestigationOptions { MaxToolCalls = 1 },
            _ => CallResponse(
                "first-call",
                "check_service_health",
                JsonArguments("""{"serviceName":"PaymentService"}""")),
            _ => CallResponse(
                "over-budget-call",
                "get_database_status",
                JsonArguments("""{"serviceName":"PaymentService"}""")),
            _ => TextResponse("The request limit was reached."));

        var result = await fixture.Service.InvestigateAsync(
            "PaymentService",
            "Gather operational evidence.",
            CancellationToken.None);

        Assert.True(
            result.Status == InvestigationStatus.LimitReached,
            $"Status={result.Status}; Iterations={result.Iterations}; " +
            $"Records={string.Join("|", result.ToolExecutions.Select(record => $"{record.ToolName}:{record.Error}"))}");
        Assert.Single(result.ToolExecutions);
        Assert.True(result.ToolExecutions[0].Success);
        Assert.Equal(1, result.TotalToolCalls);
        Assert.Equal("Maximum tool-call limit reached.", result.Reason);
        Assert.Equal(1, fixture.Handler.RequestCount);
        Assert.Equal(3, fixture.ChatClient.RequestCount);
    }

    [Fact]
    public async Task Framework_iteration_limit_counts_actual_provider_requests()
    {
        var fixture = CreateFixtureWithOptions(
            new InvestigationOptions { MaxIterations = 2 },
            _ => CallResponse(
                "call-1",
                "check_service_health",
                JsonArguments("""{"serviceName":"PaymentService"}""")),
            _ => CallResponse(
                "call-2",
                "get_database_status",
                JsonArguments("""{"serviceName":"PaymentService"}""")),
            _ => TextResponse("This response must not be requested."));

        var result = await fixture.Service.InvestigateAsync(
            "PaymentService",
            "Investigate the service.",
            CancellationToken.None);

        Assert.True(
            result.Status == InvestigationStatus.LimitReached,
            $"Status={result.Status}; Iterations={result.Iterations}; " +
            $"Records={string.Join("|", result.ToolExecutions.Select(record => $"{record.ToolName}:{record.Error}"))}");
        Assert.Equal(2, result.Iterations);
        Assert.Equal(2, fixture.ChatClient.RequestCount);
        Assert.Equal(2, fixture.Handler.RequestCount);
    }

    [Fact]
    public async Task Overall_timeout_returns_timed_out_with_actual_request_count()
    {
        var fixture = CreateAsyncFixture(
            async (_, cancellationToken) =>
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return TextResponse("Not reached.");
            },
            new InvestigationOptions { TimeoutSeconds = 1 });

        var result = await fixture.Service.InvestigateAsync(
            "PaymentService",
            "Investigate.",
            CancellationToken.None);

        Assert.Equal(InvestigationStatus.TimedOut, result.Status);
        Assert.Equal(1, result.Iterations);
    }

    [Fact]
    public async Task Caller_cancellation_returns_cancelled()
    {
        var fixture = CreateAsyncFixture(
            async (_, cancellationToken) =>
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return TextResponse("Not reached.");
            },
            new InvestigationOptions());
        using var cancellation = new CancellationTokenSource();

        var task = fixture.Service.InvestigateAsync(
            "PaymentService",
            "Investigate.",
            cancellation.Token);
        await WaitUntilAsync(() => fixture.ChatClient.RequestCount == 1);
        cancellation.Cancel();
        var result = await task;

        Assert.Equal(InvestigationStatus.Cancelled, result.Status);
        Assert.Equal(1, result.Iterations);
    }

    [Fact]
    public async Task Provider_rate_limit_is_reported_as_failed_without_exposing_provider_details()
    {
        var fixture = CreateFixture(
            _ => throw new AiProviderException(
                AiProviderError.RateLimited,
                "Provider supplied secret response text.",
                429));

        var result = await fixture.Service.InvestigateAsync(
            "PaymentService",
            "Investigate.",
            CancellationToken.None);

        Assert.Equal(InvestigationStatus.Failed, result.Status);
        Assert.Contains("RateLimited", result.Reason);
        Assert.DoesNotContain("secret", result.Response);
        Assert.Equal(1, result.Iterations);
    }

    [Fact]
    public async Task Unsuccessful_tool_result_cannot_complete_without_successful_evidence()
    {
        var fixture = CreateFixtureWithStatus(
            HttpStatusCode.InternalServerError,
            _ => CallResponse(
                "failed-health-call",
                "check_service_health",
                JsonArguments("""{"serviceName":"PaymentService"}""")),
            _ => TextResponse("Health could not be verified."));

        var result = await fixture.Service.InvestigateAsync(
            "PaymentService",
            "Check health.",
            CancellationToken.None);

        Assert.Equal(InvestigationStatus.Incomplete, result.Status);
        Assert.False(Assert.Single(result.ToolExecutions).Success);
        Assert.Equal("No successful tool evidence was retrieved.", result.Reason);
    }

    [Fact]
    public async Task Empty_final_response_is_incomplete_even_after_successful_tool()
    {
        var fixture = CreateFixture(
            _ => CallResponse(
                "health-call",
                "check_service_health",
                JsonArguments("""{"serviceName":"PaymentService"}""")),
            _ => TextResponse("   "));

        var result = await fixture.Service.InvestigateAsync(
            "PaymentService",
            "Check health.",
            CancellationToken.None);

        Assert.Equal(InvestigationStatus.Incomplete, result.Status);
        Assert.True(Assert.Single(result.ToolExecutions).Success);
        Assert.Equal(
            "The investigation ended without sufficient evidence.",
            result.Response);
    }

    [Fact]
    public async Task Execution_records_and_usage_are_aggregated_from_each_provider_request()
    {
        var fixture = CreateFixture(
            _ => WithUsage(
                CallResponse(
                    "health-call",
                    "check_service_health",
                    JsonArguments("""{"serviceName":"PaymentService"}""")),
                11,
                5,
                16),
            _ => WithUsage(TextResponse("Service is healthy."), 13, 7, 20));

        var result = await fixture.Service.InvestigateAsync(
            "PaymentService",
            "Check health.",
            CancellationToken.None);

        var record = Assert.Single(result.ToolExecutions);
        Assert.Equal("health-call", record.CallId);
        Assert.Equal("check_service_health", record.ToolName);
        Assert.True(record.Success);
        Assert.True(record.DurationMs >= 0);
        Assert.NotEqual(default, record.Timestamp);
        Assert.Equal(24, result.Usage!.InputTokenCount);
        Assert.Equal(12, result.Usage.OutputTokenCount);
        Assert.Equal(36, result.Usage.TotalTokenCount);
    }

    [Fact]
    public async Task Concurrent_investigations_have_independent_contexts_and_usage()
    {
        var handler = new StubHttpMessageHandler();
        var registry = new ServiceRegistry();
        var chatClient = new PerInvestigationChatClient();
        var service = CreateService(
            chatClient,
            handler,
            registry,
            new InvestigationOptions());

        var results = await Task.WhenAll(
            service.InvestigateAsync(
                "PaymentService",
                "investigation-one",
                CancellationToken.None),
            service.InvestigateAsync(
                "PaymentService",
                "investigation-two",
                CancellationToken.None));

        Assert.Equal(2, results.Length);
        Assert.All(
            results,
            result =>
            {
                Assert.Equal(InvestigationStatus.Completed, result.Status);
                Assert.Equal(2, result.Iterations);
                Assert.Equal(1, result.TotalToolCalls);
                Assert.True(Assert.Single(result.ToolExecutions).Success);
                Assert.Equal(3, result.Usage!.InputTokenCount);
            });
        Assert.NotEqual(results[0].InvestigationId, results[1].InvestigationId);
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task Manual_investigation_still_returns_function_calls_for_manual_execution()
    {
        var scriptedClient = new ScriptedChatClient(
            _ => CallResponse(
                "manual-call",
                "check_service_health",
                JsonArguments("""{"serviceName":"PaymentService"}""")),
            _ => TextResponse("Manual pipeline completed."));
        var fixture = CreateManualService(scriptedClient);

        var result = await fixture.InvestigateAsync(
            "PaymentService",
            "Check health.",
            CancellationToken.None);

        Assert.Equal(InvestigationStatus.Completed, result.Status);
        Assert.Equal(2, scriptedClient.RequestCount);
        Assert.Contains(
            scriptedClient.ReceivedMessages[1]
                .SelectMany(message => message.Contents)
                .OfType<FunctionResultContent>(),
            resultContent => resultContent.CallId == "manual-call");
    }

    [Fact]
    public async Task Tool_discovery_returns_declarations_without_executing_them()
    {
        var handler = new StubHttpMessageHandler();
        var registry = new ServiceRegistry();
        var options = new InvestigationOptions();
        var rawTools = new InvestigationTools(
            registry,
            new MonitoringClient(new HttpClient(handler)));
        var toolFactory = new InvestigationToolFactory(
            rawTools,
            Options.Create(options));
        var chatClient = new ScriptedChatClient(
            _ => CallResponse(
                "discovery-call",
                "check_service_health",
                JsonArguments("""{"serviceName":"PaymentService"}""")));
        var discovery = new ToolDiscoveryService(
            chatClient,
            toolFactory,
            new ConfigurationBuilder().Build());

        var response = await discovery.DiscoverAsync(
            "Check health.",
            CancellationToken.None);

        Assert.NotEmpty(response.Messages);
        Assert.Equal(1, chatClient.RequestCount);
        Assert.Equal(0, handler.RequestCount);
    }

    [Fact]
    public async Task Automatic_endpoint_preserves_development_gate_and_unknown_service_validation()
    {
        var fixture = CreateFixture(_ => TextResponse("Unused."));
        var registry = new ServiceRegistry();
        var controller = new InvestigationController(
            CreateManualService(new ScriptedChatClient(
                _ => TextResponse("Unused."))),
            fixture.Service,
            registry,
            new TestWebHostEnvironment("Development"));

        var unknownServiceResult =
            await controller.InvestigateAutomatically(
                new InvestigationRequest
                {
                    ServiceName = "MissingService",
                    Message = "Investigate."
                },
                CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(unknownServiceResult);

        var productionController = new InvestigationController(
            CreateManualService(new ScriptedChatClient(
                _ => TextResponse("Unused."))),
            fixture.Service,
            registry,
            new TestWebHostEnvironment("Production"));
        var deniedResult = await productionController
            .InvestigateAutomatically(
                new InvestigationRequest
                {
                    ServiceName = "PaymentService",
                    Message = "Investigate."
                },
                CancellationToken.None);

        Assert.IsType<NotFoundResult>(deniedResult);
        var route = typeof(InvestigationController)
            .GetMethod(nameof(
                InvestigationController.InvestigateAutomatically))!
            .GetCustomAttributes(typeof(HttpPostAttribute), false)
            .Cast<HttpPostAttribute>()
            .Single();
        Assert.Equal("automatic", route.Template);
    }

    [Fact]
    public void Automatic_DI_pipeline_keeps_manual_client_and_wraps_each_provider_request()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["AI:ApiKey"] = "test-key",
                    ["AI:BaseUrl"] = "https://api.example.invalid/v1",
                    ["AI:Model"] = "test-model"
                })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddOpsPilotAI(configuration);

        using var provider = services.BuildServiceProvider(
            validateScopes: true);
        using var scope = provider.CreateScope();
        var scopedServices = scope.ServiceProvider;
        var manualClient =
            scopedServices.GetRequiredService<IChatClient>();
        var automaticClient =
            scopedServices.GetRequiredKeyedService<IChatClient>(
                AiClientKeys.Automatic);
        var invocationClient = Assert.IsType<FunctionInvokingChatClient>(
            automaticClient.GetService(typeof(FunctionInvokingChatClient)));

        Assert.Null(manualClient.GetService(
            typeof(FunctionInvokingChatClient)));
        Assert.Equal(4, invocationClient.MaximumIterationsPerRequest);
        Assert.False(invocationClient.AllowConcurrentInvocation);
        Assert.True(invocationClient.TerminateOnUnknownCalls);
        var telemetry = Assert.IsType<AiTelemetryChatClient>(
            GetInnerClient(invocationClient));
        var resilience = Assert.IsType<AiResilienceChatClient>(
            GetInnerClient(telemetry));
        Assert.IsType<InvestigationRequestTrackingChatClient>(
            GetInnerClient(resilience));
        Assert.IsType<AutomaticInvestigationService>(
            scopedServices.GetRequiredService<
                AutomaticInvestigationService>());
    }

    private static AutomaticFixture CreateFixture(
        params Func<int, ChatResponse>[] responses)
    {
        return CreateFixtureCore(
            new ScriptedChatClient(responses),
            new StubHttpMessageHandler(),
            new InvestigationOptions());
    }

    private static AutomaticFixture CreateAsyncFixture(
        Func<int, CancellationToken, Task<ChatResponse>> response,
        InvestigationOptions options)
    {
        return CreateFixtureCore(
            new ScriptedChatClient(
                new Func<int, CancellationToken, Task<ChatResponse>>[]
                {
                    response
                }),
            new StubHttpMessageHandler(),
            options);
    }

    private static AutomaticFixture CreateFixtureWithOptions(
        InvestigationOptions options,
        params Func<int, ChatResponse>[] responses)
    {
        return CreateFixtureCore(
            new ScriptedChatClient(responses),
            new StubHttpMessageHandler(),
            options);
    }

    private static AutomaticFixture CreateFixtureWithStatus(
        HttpStatusCode statusCode,
        params Func<int, ChatResponse>[] responses)
    {
        return CreateFixtureCore(
            new ScriptedChatClient(responses),
            new StubHttpMessageHandler(statusCode),
            new InvestigationOptions());
    }

    private static AutomaticFixture CreateFixtureWithHandler(
        int handlerDelayMilliseconds,
        params Func<int, ChatResponse>[] responses)
    {
        return CreateFixtureCore(
            new ScriptedChatClient(responses),
            new StubHttpMessageHandler(
                delayMilliseconds: handlerDelayMilliseconds),
            new InvestigationOptions());
    }

    private static AutomaticFixture CreateFixtureCore(
        ScriptedChatClient chatClient,
        StubHttpMessageHandler handler,
        InvestigationOptions options)
    {
        var telemetryLogger =
            new CapturingLogger<AiTelemetryChatClient>();
        var service = CreateService(
            chatClient,
            handler,
            new ServiceRegistry(),
            options,
            telemetryLogger);
        return new AutomaticFixture(
            service,
            chatClient,
            handler,
            telemetryLogger);
    }

    private static AutomaticInvestigationService CreateService(
        IChatClient scriptedClient,
        StubHttpMessageHandler handler,
        ServiceRegistry registry,
        InvestigationOptions options,
        CapturingLogger<AiTelemetryChatClient>? telemetryLogger = null)
    {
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
        var pipeline = new ChatClientBuilder(scriptedClient)
            .UseFunctionInvocation(configure: functionInvocationClient =>
            {
                functionInvocationClient.MaximumIterationsPerRequest =
                    options.MaxIterations;
                functionInvocationClient.AllowConcurrentInvocation = false;
                functionInvocationClient.TerminateOnUnknownCalls = true;
                functionInvocationClient.IncludeDetailedErrors = false;
                functionInvocationClient.FunctionInvoker =
                    (invocationContext, cancellationToken) =>
                    {
                        if (invocationContext.Function is
                            GuardedInvestigationAIFunction guardedFunction)
                        {
                            return guardedFunction.InvokeGuardedAsync(
                                invocationContext.CallContent?.CallId,
                                invocationContext.Arguments,
                                cancellationToken);
                        }

                        invocationContext.Terminate = true;
                        return ValueTask.FromResult<object?>(
                            new
                            {
                                error =
                                    "Unregistered function was rejected."
                            });
                    };
            })
            .Use(innerClient => new AiTelemetryChatClient(
                innerClient,
                telemetryLogger
                    ?? new CapturingLogger<AiTelemetryChatClient>()))
            .Use(innerClient => new AiResilienceChatClient(
                innerClient,
                TimeSpan.FromSeconds(30)))
            .Use(innerClient =>
                new InvestigationRequestTrackingChatClient(innerClient))
            .Build();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["AI:MaxOutputTokens"] = "512"
                })
            .Build();
        return new AutomaticInvestigationService(
            pipeline,
            factory,
            executor,
            registry,
            Options.Create(options),
            configuration,
            NullLogger<AutomaticInvestigationService>.Instance);
    }

    private static InvestigationService CreateManualService(
        IChatClient client)
    {
        var registry = new ServiceRegistry();
        var options = new InvestigationOptions();
        var tools = new InvestigationTools(
            registry,
            new MonitoringClient(new HttpClient(
                new StubHttpMessageHandler())));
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
        return new InvestigationService(
            client,
            factory,
            executor,
            registry,
            NullLogger<InvestigationService>.Instance,
            Options.Create(options),
            new ConfigurationBuilder().Build());
    }

    private static ChatResponse CallResponse(
        string callId,
        string name,
        IDictionary<string, object?> arguments)
    {
        return new ChatResponse(
            new ChatMessage(
                ChatRole.Assistant,
                [new FunctionCallContent(callId, name, arguments)]));
    }

    private static ChatResponse MultipleCallsResponse()
    {
        return new ChatResponse(
            new ChatMessage(
                ChatRole.Assistant,
                [
                    new FunctionCallContent(
                        "health-call",
                        "check_service_health",
                        JsonArguments(
                            """{"serviceName":"PaymentService"}""")),
                    new FunctionCallContent(
                        "logs-call",
                        "get_recent_logs",
                        JsonArguments(
                            """{"serviceName":"PaymentService","limit":2}"""))
                ]));
    }

    private static Dictionary<string, object?> JsonArguments(string json)
    {
        return JsonSerializer.Deserialize<Dictionary<string, object?>>(json)
            ?? throw new InvalidOperationException(
                "Provider-style test arguments did not deserialize.");
    }

    private static ChatResponse TextResponse(string text)
    {
        return new ChatResponse(
            new ChatMessage(ChatRole.Assistant, text));
    }

    private static ChatResponse WithUsage(
        ChatResponse response,
        long input,
        long output,
        long total)
    {
        response.Usage = new UsageDetails
        {
            InputTokenCount = input,
            OutputTokenCount = output,
            TotalTokenCount = total
        };
        return response;
    }

    private static IChatClient GetInnerClient(IChatClient client)
    {
        var property = client.GetType().GetProperty(
            "InnerClient",
            BindingFlags.Instance |
            BindingFlags.Public |
            BindingFlags.NonPublic);
        return Assert.IsAssignableFrom<IChatClient>(
            property?.GetValue(client));
    }

    private static async Task WaitUntilAsync(
        Func<bool> predicate)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!predicate() && DateTime.UtcNow < deadline)
            await Task.Delay(10);

        Assert.True(predicate(), "Condition was not reached before timeout.");
    }

    private sealed record AutomaticFixture(
        AutomaticInvestigationService Service,
        ScriptedChatClient ChatClient,
        StubHttpMessageHandler Handler,
        CapturingLogger<AiTelemetryChatClient> TelemetryLogger);

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        private readonly ConcurrentQueue<string> _messages = new();

        public IReadOnlyCollection<string> Messages => _messages.ToArray();

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            _messages.Enqueue(formatter(state, exception));
        }
    }

    private sealed class StubHttpMessageHandler(
        HttpStatusCode statusCode = HttpStatusCode.OK,
        int delayMilliseconds = 0) : HttpMessageHandler
    {
        private int _requestCount;
        private int _activeRequests;
        private int _maximumConcurrentRequests;

        public int RequestCount => Volatile.Read(ref _requestCount);
        public int MaximumConcurrentRequests =>
            Volatile.Read(ref _maximumConcurrentRequests);
        public string LastPathAndQuery { get; private set; } = string.Empty;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requestCount);
            var active = Interlocked.Increment(ref _activeRequests);
            UpdateMaximum(active);
            LastPathAndQuery = request.RequestUri?.PathAndQuery ?? string.Empty;

            try
            {
                if (delayMilliseconds > 0)
                    await Task.Delay(delayMilliseconds, cancellationToken);

                var content = LastPathAndQuery.StartsWith(
                    "/api/logs",
                    StringComparison.OrdinalIgnoreCase)
                    ? """{"serviceName":"PaymentService","count":1,"logs":[{"id":"00000000-0000-0000-0000-000000000001","timestamp":"2026-01-01T00:00:00Z","level":"Information","serviceName":"PaymentService","eventCode":"SERVICE_STARTED","message":"Service started.","traceId":null}]}"""
                    : """{"serviceName":"PaymentService","status":"Healthy","databaseStatus":"Available","timestamp":"2026-01-01T00:00:00Z","uptimeSeconds":10}""";
                return new HttpResponseMessage(statusCode)
                {
                    Content = new StringContent(
                        content,
                        Encoding.UTF8,
                        "application/json")
                };
            }
            finally
            {
                Interlocked.Decrement(ref _activeRequests);
            }
        }

        private void UpdateMaximum(int candidate)
        {
            var current = Volatile.Read(ref _maximumConcurrentRequests);
            while (candidate > current)
            {
                var previous = Interlocked.CompareExchange(
                    ref _maximumConcurrentRequests,
                    candidate,
                    current);
                if (previous == current)
                    return;
                current = previous;
            }
        }
    }

    private sealed class PerInvestigationChatClient : IChatClient
    {
        private readonly ConcurrentDictionary<string, int> _requestCounts =
            new(StringComparer.Ordinal);

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var messageArray = messages.ToArray();
            var userMessage = messageArray
                .First(message => message.Role == ChatRole.User)
                .Text;
            var requestKey = userMessage
                .Split('\n', 2)
                .Last();
            var requestNumber = _requestCounts.AddOrUpdate(
                requestKey,
                1,
                (_, current) => current + 1);

            if (requestNumber == 1)
            {
                return Task.FromResult(WithUsage(
                    CallResponse(
                        $"call-{requestKey}",
                        "check_service_health",
                        JsonArguments(
                            """{"serviceName":"PaymentService"}""")),
                    1,
                    1,
                    2));
            }

            return Task.FromResult(WithUsage(
                TextResponse($"Completed {requestKey}."),
                2,
                1,
                3));
        }

        public async IAsyncEnumerable<ChatResponseUpdate>
            GetStreamingResponseAsync(
                IEnumerable<ChatMessage> messages,
                ChatOptions? options = null,
                [System.Runtime.CompilerServices.EnumeratorCancellation]
                CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            yield break;
        }

        public object? GetService(
            Type serviceType,
            object? serviceKey = null)
        {
            return serviceType.IsInstanceOfType(this)
                ? this
                : null;
        }

        public void Dispose()
        {
        }
    }

    private sealed class TestWebHostEnvironment(string environmentName)
        : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "OpsPilot.Tests";
        public IFileProvider WebRootFileProvider { get; set; } =
            new NullFileProvider();
        public string WebRootPath { get; set; } = string.Empty;
        public string EnvironmentName { get; set; } = environmentName;
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } =
            new NullFileProvider();
    }
}
