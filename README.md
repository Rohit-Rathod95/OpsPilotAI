# OpsPilotAI
OpsPilot AI is an agentic IT operations platform built in .NET that investigates application incidents using logs, health checks and runbooks, proposes fixes, and executes them only after human approval, then verifies recovery.
# OpsPilot AI

OpsPilot AI is an ASP.NET Core IT operations platform built with
Microsoft.Extensions.AI. M3 added manual, read-only tool calling; M4.4 adds a
separate automatic function-invocation endpoint. Both paths validate and
execute only the deterministic, read-only C# tools.

## M3 architecture

```mermaid
sequenceDiagram
    participant U as User
    participant API as OpsPilot API
    participant I as Investigation Service
    participant LLM as Groq LLM
    participant T as C# Investigation Tools
    participant D as Demo PaymentService

    U->>API: POST /api/ai/investigations
    API->>I: serviceName + message
    I->>LLM: system + user messages + tool definitions
    LLM-->>I: text and/or FunctionCallContent
    I->>I: validate name, service, arguments and budgets
    I->>T: invoke approved read-only function
    T->>D: HTTP health/log request
    D-->>T: current evidence or failure
    T-->>I: ToolResult
    I->>LLM: complete assistant message + FunctionResultContent
    LLM-->>I: further tool calls or final text
    I-->>API: InvestigationResult
    API-->>U: JSON investigation timeline
```

### Tool discovery versus execution

- `/api/ai/tools/definitions` exposes generated AIFunction JSON schemas.
- `/api/ai/tools/discover` sends tool definitions to the model and returns
  requested `FunctionCallContent`; it does not execute tools.
- `/api/ai/investigations` runs the manual execution loop and executes only
  allowlisted read-only functions.
- `/api/ai/investigations/automatic` uses
  `FunctionInvokingChatClient` with per-investigation guarded tools and the
  same validation, execution, and budget controls.
- `/api/ai/embeddings/generate` and `/api/ai/embeddings/similarity` provide
  Development-only Voyage embedding diagnostics. Embeddings use the
  provider-independent `IEmbeddingGenerator<string, Embedding<float>>`
  abstraction; they do not participate in investigations.

`AIFunctionFactory.Create` converts deterministic C# methods into AI-compatible
functions. The stable names are `check_service_health`,
`get_recent_logs`, and `get_database_status`. `CancellationToken` is excluded
from the generated schemas.

## Manual function-calling loop

1. The API validates the selected registered service.
2. The investigation service creates the system and user messages.
3. `ChatOptions.Tools` supplies the registered functions and
   `ChatToolMode.Auto` permits tool requests.
4. The model response is inspected for `FunctionCallContent`.
5. The application verifies the name, arguments, selected service, and log
   limit before invoking `AIFunction.InvokeAsync`.
6. Each tool result is returned using a `FunctionResultContent` with the
   matching `CallId`.
7. The complete returned assistant message is appended to history together
   with tool result messages, preserving message and call metadata.
8. The conversation is sent back to the model until text is returned or a
   configured limit is reached.

Unknown functions, unsupported arguments, unknown services, malformed values,
and repeated identical calls are rejected as data rather than executed.
Tool output and operational log content are never interpreted as instructions.

## Automatic function invocation

The automatic endpoint uses the separately keyed automatic chat client.
`FunctionInvokingChatClient` invokes only guarded `AIFunction` wrappers, which
delegate validation, duplicate detection, budget reservations, and execution to
the shared investigation tool executor. Unknown calls terminate safely.
Function calls run sequentially, and the configured iteration limit counts
actual provider requests, including the initial and final-response requests.

## Execution budgets and status

Defaults are:

- 4 LLM iterations
- 6 tool calls
- 5 logs per call
- 60 seconds overall timeout

Investigation statuses:

- `Completed`: tool evidence was retrieved and the loop returned a final
  evidence-based response.
- `Incomplete`: no sufficient successful evidence was retrieved.
- `LimitReached`: an iteration or tool-call limit stopped execution.
- `Failed`: provider or application failure prevented completion.
- `TimedOut`: the overall investigation timeout expired.
- `Cancelled`: caller cancellation was requested.

A successful HTTP 503 health response is valid evidence; the tool returns
`Success=true` with unhealthy status data.

## Development endpoints

These endpoints are development-only:

- `GET /api/ai/tools/definitions`
- `POST /api/ai/tools/discover`
- `POST /api/ai/investigations`
- `POST /api/ai/investigations/automatic`
- `POST /api/ai/embeddings/generate`
- `POST /api/ai/embeddings/similarity`
- `GET /api/tools/services`
- `GET /api/tools/health/{serviceName}`
- `GET /api/tools/logs/{serviceName}?limit=5`
- `GET /api/tools/database/{serviceName}`

Example discovery:

```bash
curl -X POST http://localhost:5080/api/ai/tools/discover \
  -H "Content-Type: application/json" \
  -d '{"message":"Check the current health of PaymentService"}'
```

Example investigation:

```bash
curl -X POST http://localhost:5080/api/ai/investigations \
  -H "Content-Type: application/json" \
  -d '{"serviceName":"PaymentService","message":"Investigate why payment requests are failing."}'
```

Example automatic investigation:

```bash
curl -X POST http://localhost:5080/api/ai/investigations/automatic \
  -H "Content-Type: application/json" \
  -d '{"serviceName":"PaymentService","message":"Investigate why payment requests are failing."}'
```

Example embedding generation:

```bash
curl -X POST http://localhost:5080/api/ai/embeddings/generate \
  -H "Content-Type: application/json" \
  -d '{"texts":["Payment database connection failed.","Unable to connect to the payment database."],"inputType":"document"}'
```

Example semantic similarity ranking:

```bash
curl -X POST http://localhost:5080/api/ai/embeddings/similarity \
  -H "Content-Type: application/json" \
  -d '{"query":"Payment database connection failed.","documents":["Unable to connect to the payment database.","JWT authentication token expired."]}'
```

The similarity endpoint returns cosine similarity scores, not probabilities or
confidence percentages. Voyage credentials are supplied through
`Embeddings:ApiKey` (for local development, use .NET User Secrets); they are
not stored in `appsettings.json`. Missing embedding credentials do not prevent
the chat clients from being configured, but an embedding request returns a
safe provider-configuration error.

## Run the applications

Terminal 1:

```bash
cd /d/OpsPilotAI
dotnet run --project src/OpsPilot.DemoService/OpsPilot.DemoService.csproj
```

Terminal 2:

```bash
cd /d/OpsPilotAI
dotnet run --project src/OpsPilot.API/OpsPilot.API.csproj
```

## Live scenarios

Healthy:

```bash
curl -X POST http://localhost:5090/api/simulation/database/up
curl -X POST http://localhost:5080/api/ai/investigations \
  -H "Content-Type: application/json" \
  -d '{"serviceName":"PaymentService","message":"Investigate the current service health."}'
```

Database outage and failed payment:

```bash
curl -X POST http://localhost:5090/api/simulation/database/down
curl -X POST http://localhost:5090/api/payments \
  -H "Content-Type: application/json" \
  -d '{"amount":19.99,"currency":"USD"}'
curl -X POST http://localhost:5080/api/ai/investigations \
  -H "Content-Type: application/json" \
  -d '{"serviceName":"PaymentService","message":"Investigate why payments are failing."}'
```

Service unreachable:

```bash
# Stop DemoService, then run:
curl -X POST http://localhost:5080/api/ai/investigations \
  -H "Content-Type: application/json" \
  -d '{"serviceName":"PaymentService","message":"Investigate PaymentService."}'
```

Recovery:

```bash
curl -X POST http://localhost:5090/api/simulation/database/up
curl -X POST http://localhost:5090/api/payments \
  -H "Content-Type: application/json" \
  -d '{"amount":19.99,"currency":"USD"}'
```

Unsupported service:

```bash
curl -X POST http://localhost:5080/api/ai/investigations \
  -H "Content-Type: application/json" \
  -d '{"serviceName":"OtherService","message":"Investigate this service."}'
```

Malicious instruction requests are not capabilities because no URL, shell,
file, simulation, remediation, or mutation tool is registered.

## Automated tests

```bash
dotnet test tests/OpsPilot.AI.Tests/OpsPilot.AI.Tests.csproj
```

The tests use scripted `IChatClient` responses and fake HTTP handlers. They do
not call Groq or the internet. Evaluation of natural-language diagnosis quality
is separate and live; passing unit tests does not guarantee prompt-injection
resistance or diagnosis accuracy.
