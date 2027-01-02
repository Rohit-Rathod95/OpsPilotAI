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

## M5.2 PostgreSQL knowledge persistence foundation

`OpsPilot.Infrastructure` owns PostgreSQL persistence, EF Core mappings,
migrations, and the `OpsPilotDbContext`. The API depends on Infrastructure;
Infrastructure does not depend on the API or AI projects. This milestone adds
only the schema and persistence foundation; ingestion, chunking, retrieval, and
agent integration are not included.

The context maps `KnowledgeDocument` and `KnowledgeChunk` to the private
`opspilot` schema. Embeddings use pgvector's `extensions.vector(1024)` type.
Supabase's `vector` extension must already be enabled in the `extensions`
schema before applying the migration. The initial migration deliberately does
not create or drop this shared extension. Migration history is stored in
`opspilot.__ef_migrations_history`; the migration enables RLS on both knowledge
tables without adding policies or grants. No migrations run automatically at
API startup.

### Supabase setup and secrets

1. In the Supabase Dashboard for a dedicated development project, enable the
   `vector` database extension and verify its schema is `extensions`.
2. Keep `opspilot` out of the Supabase Data API exposed schemas list. Do not
   grant `PUBLIC`, `anon`, or `authenticated` access to it.
3. Configure the API's local .NET User Secrets with an Npgsql connection
   string:

   ```bash
   dotnet user-secrets set "ConnectionStrings:OpsPilotDb" "Host=db.<project-ref>.supabase.co;Port=5432;Database=postgres;Username=postgres;Password=<development-password>;SSL Mode=VerifyFull" --project src/OpsPilot.API/OpsPilot.API.csproj
   ```

   PostgreSQL connection URIs are also accepted. Values remain server-side.
   The Infrastructure registration enforces certificate-verified TLS
   (`SSL Mode=VerifyFull`), with a 10-second connection timeout and a
   15-second command timeout. Install or configure the trusted root certificate
   if the host's trust store cannot validate the Supabase certificate; do not
   disable certificate validation.

The migration credential is a development/deployment credential with the
privileges needed to create and own the private schema, tables, indexes, RLS
settings, and migration history. Do not use it as the API's long-lived runtime
credential. A future runtime credential should be a separate least-privilege
PostgreSQL role with only the required schema `USAGE` and table operations.
PostgreSQL role privileges and RLS are separate controls: RLS is enabled with
no policies, so non-owner roles have no row access until narrowly scoped
policies are intentionally added. Table owners can bypass RLS unless
`FORCE ROW LEVEL SECURITY` is enabled; PostgreSQL administrators/superusers
can bypass it. RLS does not constrain a database administrator.

### Packages and EF tooling

Pinned stable versions in `OpsPilot.Infrastructure`:

| Package | Version | Compatibility note |
| --- | --- | --- |
| `Microsoft.EntityFrameworkCore` | `10.0.16` | EF Core 10 |
| `Microsoft.EntityFrameworkCore.Relational` | `10.0.16` | Explicitly aligned with EF Core |
| `Microsoft.EntityFrameworkCore.Design` | `10.0.16` | Design-time tooling; private asset |
| `Npgsql.EntityFrameworkCore.PostgreSQL` | `10.0.4` | NuGet metadata requires EF Core 10.0.15 or later |
| `Pgvector.EntityFrameworkCore` | `0.3.0` | Its upstream README lists EF Core 9, 10, and 11 support |

`Microsoft.EntityFrameworkCore.Design` is also privately referenced by the API
startup project because `dotnet-ef` requires it there. The repository-local
tool manifest pins `dotnet-ef` `10.0.16`. Provider configuration uses
`NpgsqlDbContextOptionsBuilder.UseVector()` and the Npgsql model-builder API
`HasPostgresExtension("extensions", "vector")`; the schema is the first
argument to that provider method. The column mapping explicitly uses
`extensions.vector(1024)` so generated SQL does not rely on `search_path`.

### Apply the migration (Git Bash)

Run these commands from the repository root only against the dedicated
development database. They do not print or place the connection string in
command history:

```bash
dotnet tool restore
ASPNETCORE_ENVIRONMENT=Development dotnet ef database update \
  --project src/OpsPilot.Infrastructure/OpsPilot.Infrastructure.csproj \
  --startup-project src/OpsPilot.API/OpsPilot.API.csproj \
  --context OpsPilotDbContext
```

To review a fresh idempotent SQL script before applying it:

```bash
ASPNETCORE_ENVIRONMENT=Development dotnet ef migrations script --idempotent \
  --project src/OpsPilot.Infrastructure/OpsPilot.Infrastructure.csproj \
  --startup-project src/OpsPilot.API/OpsPilot.API.csproj \
  --context OpsPilotDbContext \
  --output /tmp/ops-pilot-knowledge-schema.sql
```

The generated SQL creates `opspilot`, both knowledge tables, their checks and
indexes, the private migration-history table, and RLS settings. It references
`extensions.vector(1024)` and does not create/drop the vector extension. No
remote migration was applied as part of this change.

### Database status and opt-in PostgreSQL verification

Start the API in Development and check the read-only status endpoint:

```bash
curl --fail-with-body http://localhost:5222/api/knowledge/database/status
```

It returns only booleans. A `503` indicates the database could not be reached,
the vector extension is not in `extensions`, or the knowledge tables are
missing/not RLS-enabled. The endpoint is not exposed outside Development.

Automated tests use EF model metadata and synthetic configuration; they do not
need Supabase credentials or make external requests. To opt in to the separate
PostgreSQL integration test, provide a dedicated test database connection
string interactively, after applying the migration to that test database:

```bash
read -rsp "Dedicated PostgreSQL test connection string: " OPSPILOT_TEST_CONNECTION_STRING
echo
export OPSPILOT_TEST_CONNECTION_STRING
dotnet test tests/OpsPilot.AI.Tests/OpsPilot.AI.Tests.csproj \
  --filter "FullyQualifiedName~PostgresKnowledgePersistenceIntegrationTests"
unset OPSPILOT_TEST_CONNECTION_STRING
```

That test inserts one document and two synthetic 1024-dimensional vectors,
reads a vector back, verifies cosine-distance ordering, and deletes its unique
test document (cascading to its chunks) in a `finally` cleanup. It does not call
Voyage or consume embedding-provider quota. Do not point it at production data.
