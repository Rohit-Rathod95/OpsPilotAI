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

## M5.3 Markdown runbook processing

The repository-level `knowledge/runbooks/` directory contains operational
reference documents:

- `database-connection-failure.md`
- `http-500-503-errors.md`
- `connection-pool-exhaustion.md`
- `service-unreachable.md`
- `service-recovery-verification.md`

Runbooks use a consistent Markdown structure: title, purpose, symptoms,
possible causes, required evidence, diagnostic procedure, recommended
remediation, verification procedure, escalation conditions, and safety
considerations. They are reference knowledge, not executable instructions.
The demo `PaymentService` uses in-memory simulated database availability; it
does not connect to a real payment database. In particular, the demo reports a
simulated 503 when its flag is unavailable, and its localhost monitoring
target on port 5090 differs from the DemoService launch-profile HTTP port
5276.

`OpsPilot.AI.Knowledge` provides independent, deterministic processing:

1. Validate a stable relative source identifier; backslashes are canonicalized
   to `/`, and absolute paths, empty path segments, and `.`/`..` traversal
   segments are rejected. No path is opened or read.
2. Normalize CRLF and standalone CR to LF and remove one leading UTF-8 BOM.
3. Parse ATX H1-H6 and Setext H1/H2 headings, retaining heading hierarchy,
   paragraphs, lists, tables, and fenced code as Markdown text. A heading-like
   line in a fenced block is content, not a section boundary. The first valid
   H1 is the title; if absent, the title is derived from the source filename.
4. Compute lowercase SHA-256 over the UTF-8 bytes of the normalized Markdown.
   This normalization makes equivalent LF/CRLF input hash identically; other
   content changes produce a different hash.
5. Split section bodies into deterministic, heading-prefixed chunks. Short
   sections stay together; oversized sections prefer paragraph boundaries,
   then sentence/whitespace boundaries, and finally Unicode-safe text
   boundaries. Overlap is used only between pieces split from the same
   section block. Fenced code blocks are re-wrapped when they can be split
   safely.

Chunk defaults live in `Knowledge:Chunking` in `src/OpsPilot.API/appsettings.json`:

| Setting | Default | Meaning |
| --- | ---: | --- |
| `TargetTokens` | 400 | Preferred estimated chunk size, including heading context |
| `OverlapTokens` | 50 | Maximum preferred overlap within a split block |
| `MaxChunkTokens` | 600 | Hard bound for each estimated chunk, including its heading prefix |

Token estimates are approximate: this implementation counts Unicode scalar
values and estimates one token per four scalars, including whitespace and
Markdown syntax. This is deterministic and dependency-free, but it is not the
Voyage tokenizer and must not be interpreted as an exact provider token count.
The processor accepts at most 512 KiB of UTF-8 Markdown; the Development HTTP
endpoint also caps the complete request body at 1 MiB.

### Development-only document preview

`POST /api/knowledge/documents/preview` accepts Markdown content in the
request body, never a server file path. It returns the title, canonical
source, normalized-content hash, section and chunk counts, heading hierarchy,
estimated token count, and chunk content. It does not call Voyage, write to
PostgreSQL, or access Supabase. Invalid input is returned as ProblemDetails;
the endpoint is not available outside Development.

Example:

```bash
curl --fail-with-body -X POST http://localhost:5222/api/knowledge/documents/preview \
  -H "Content-Type: application/json" \
  -d '{"source":"runbooks/database-connection-failure.md","content":"# Database Connection Failure\n\n## Symptoms\nHTTP 503 and database unavailable."}'
```

The response contains the following shape (the hash is a lowercase SHA-256
value generated from the exact normalized content):

```json
{
  "title": "Database Connection Failure",
  "source": "runbooks/database-connection-failure.md",
  "contentHash": "dc869ec52bdecc1c32fef59b160268b8f707f411973107e9dd85b11ae4f5011f",
  "sectionCount": 2,
  "chunkCount": 1,
  "chunks": [
    {
      "index": 0,
      "headingHierarchy": ["Database Connection Failure", "Symptoms"],
      "estimatedTokenCount": 21,
      "content": "# Database Connection Failure\n\nSection: Symptoms\n\nHTTP 503 and database unavailable."
    }
  ]
}
```

This is preparation for a later ingestion milestone only. M5.3 does not
generate embeddings, persist documents, retrieve chunks, expose runbook tools,
or integrate knowledge into agent responses.

## M5.4 Embedding and document ingestion

The Development-only `POST /api/knowledge/documents/ingest` endpoint passes
the supplied relative source and Markdown through the M5.3 processing
service, generates document-input Voyage embeddings, and persists the
document/chunks using Infrastructure's PostgreSQL store. It does not read
server paths, return vectors, call Groq, or perform retrieval. The existing
`EmbeddingService` and Voyage adapter remain the only embedding provider path.
Each generated chunk is paired with the vector at the same returned batch
index; requests are split at the configured `Embeddings:MaxBatchSize` (16 by
default). Every batch is validated for count, model, dimension, and finite
values before any write transaction begins. Provider token usage is returned
only when every successful batch reports it.

For example:

```bash
curl --fail-with-body -X POST http://localhost:5222/api/knowledge/documents/ingest \
  -H "Content-Type: application/json" \
  -d '{"source":"runbooks/database-connection-failure.md","content":"# Database Connection Failure\n\n## Symptoms\nHTTP 503 and database unavailable."}'
```

The response includes `documentId`, `documentTitle`, `sourceIdentifier`,
`contentHash`, `status` (`Created`, `Updated`, or `Skipped`), `chunkCount`,
`embeddingsGenerated`, `embeddingModel`, `embeddingDimensions`, optional
`totalTokens`, and `durationMilliseconds`. A newly created document returns
`201 Created` with a `Location` for its document-details endpoint. Updated
and skipped documents return `200 OK`. An unchanged compatible document is
skipped before making any provider request.

### Compatibility and migration

The M5.2 schema already stores the normalized-content hash, each chunk's
embedding model, and a fixed `vector(1024)` column. It did not store which
parser/chunker/token-estimator settings created those chunks. M5.4 adds a
nullable `processing_fingerprint` column to `opspilot.knowledge_documents`.
The fingerprint is a SHA-256 digest of explicit parser, chunker, estimator,
chunking-option, and embedding-dimension versions/settings. It does not alter
the M5.3 `content_hash` meaning. The configured and stored chunk model,
1024-dimensional schema, fingerprint, content hash, chunk count, and
contiguous zero-based indexes must all match before a skip is allowed.
Existing rows have a null fingerprint and are treated as stale so a
subsequent ingestion safely regenerates their chunks.

The migration `AddProcessingFingerprint` only adds this nullable column and a
check constraint; it does not change RLS, grants, the shared vector extension,
or existing document/chunk data. No migration is automatically applied at
startup. Review/apply it only against the dedicated development database:

```bash
dotnet tool restore
ASPNETCORE_ENVIRONMENT=Development dotnet ef database update \
  --project src/OpsPilot.Infrastructure/OpsPilot.Infrastructure.csproj \
  --startup-project src/OpsPilot.API/OpsPilot.API.csproj \
  --context OpsPilotDbContext
```

No remote migration was applied as part of this milestone.

### Transactions and concurrency

All requested embeddings are generated and validated before the store opens
its write transaction. Inside the transaction, Infrastructure acquires a
PostgreSQL transaction-scoped advisory lock derived from the stable source,
re-reads the document, and rechecks compatibility. It then either skips,
creates the document, or replaces its chunks while preserving the document
ID and `CreatedAt`; changed documents receive a new `UpdatedAt`. The document
update, old-chunk deletion, new-chunk insertion, and commit are atomic. A
provider or database-write failure does not replace the previously committed
document. The existing unique source index remains the final database
invariant; correctness does not depend on an in-memory lock.

The advisory lock is held only during the short database commit transaction,
never during provider calls. If simultaneous requests for a previously unseen
source both pass the initial read, both may generate embeddings; the
transactional recheck still ensures one persisted document and prevents
duplicate chunk indexes. A same-content request serialized after another
commit returns `Skipped`.

### Read-only development endpoints

- `GET /api/knowledge/documents?page=1&pageSize=20` returns bounded pages
  (page size 1-100) of document metadata and chunk counts.
- `GET /api/knowledge/documents/{id}` returns document metadata and
  vector-free chunk summaries (index, model, dimensions, content length, and
  timestamp). It does not return chunk bodies or embedding values.

All ingestion and document-list/details routes are hidden outside Development.
The existing preview and database-status routes are preserved. Missing
database configuration is reported only when a database-backed endpoint is
requested; existing AI and investigation routes do not eagerly resolve the
database.

### Ingest repository runbooks

With the API running in Development, migrate the dedicated database first,
then run the repository script sequentially:

```bash
bash scripts/ingest-runbooks.sh
```

The optional first argument or `OPSPILOT_API_BASE_URL` environment variable
sets the API base URL (default `http://localhost:5222`). The script uses
Python 3 to safely encode UTF-8 JSON, `curl` to submit each stable
`runbooks/<filename>` source, and prints only status/chunk/model summaries.
It reads no secrets, invokes no provider directly, and is safe to rerun because
idempotency is enforced server-side. The script was not run during
implementation; it would call the configured embedding provider.

### Opt-in PostgreSQL verification

Unit tests use fake embedding providers and stores; they make no provider or
database network calls. Three opt-in PostgreSQL tests cover transactional
replacement and rollback, the unique source constraint, and concurrent
same-source writes using transaction-scoped advisory locks. After applying
the migration to a dedicated test database, run them with:

```bash
read -rsp "Dedicated PostgreSQL test connection string: " OPSPILOT_TEST_CONNECTION_STRING
echo
export OPSPILOT_TEST_CONNECTION_STRING
dotnet test tests/OpsPilot.AI.Tests/OpsPilot.AI.Tests.csproj \
  --filter "FullyQualifiedName~KnowledgeDocumentStoreIntegrationTests"
unset OPSPILOT_TEST_CONNECTION_STRING
```

These tests use synthetic 1024-dimensional vectors; they do not call Voyage.
The test database role must be allowed to access the private `opspilot`
schema. Do not use production credentials or data.

Known limitations: concurrent first-time requests can duplicate provider work
before the final database lock; stored vectors remain fixed at 1024 dimensions;
and this milestone does not add semantic search or agent access. M5.5 can build
retrieval on these persisted chunks without changing the ingestion contract.
