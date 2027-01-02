# Connection Pool Exhaustion

## Purpose

Provide a cautious diagnostic checklist for suspected exhaustion of an
application's database connection pool.

The OpsPilot demo does not create database connections or model a connection
pool. Its database availability is an in-memory simulation; pool exhaustion
must be confirmed from the actual application's telemetry and database
metrics.

## Symptoms

- Requests wait for a connection and then time out.
- Latency rises under concurrency while database queries may remain fast.
- Pool usage approaches its configured limit, with few or no idle connections.
- Errors may occur in bursts and recover as in-flight work completes.
- The demo's simulated 503 is not evidence of pool exhaustion.

## Possible causes

- Connections or data readers are not disposed promptly.
- Transactions or queries run longer than expected.
- Application concurrency exceeds configured pool capacity.
- A database or network slowdown causes connections to remain occupied.
- Leaked/background work, retries, or increased replica count multiplies
  connection demand.

## Required evidence

Collect pool active/idle/waiting counts, acquisition wait and timeout rates,
query and transaction duration, request concurrency, instance/replica count,
and sanitized connection errors over the same UTC interval. Confirm the
configured pool size through the approved configuration path without
disclosing the connection string or credentials.

## Diagnostic procedure

1. Confirm the issue using pool wait/timeout telemetry; do not infer it from
   generic HTTP 500/503 responses.
2. Compare pool saturation with database CPU, connections, query latency,
   network errors, and application request concurrency.
3. Identify long-lived requests, transactions, queries, or unreleased
   resources using approved traces and database monitoring.
4. Check for changes in deployment count, concurrency, retry behavior, and
   connection configuration.
5. Exclude the OpsPilot demo's simulated database-down state; it has no
   PostgreSQL pool to inspect.

## Recommended remediation

- Fix verified connection/resource lifetime or slow-query issues through a
  reviewed code or query change.
- Coordinate capacity changes with the database owner after estimating
  aggregate connections across all instances.
- Use only the application's approved backpressure and retry policy.
- Do not increase pool limits blindly; this can shift overload to the
  database. Do not restart services to clear pools without approval.

## Verification procedure

With an approved change, observe pool wait time, active/idle counts, query
latency, database connection count, and request errors under representative
load. Confirm the pool remains below its operational limits and no resource
leaks recur.

## Escalation conditions

Escalate to application and database owners if saturation persists, the
database approaches its connection limit, queueing threatens data processing,
or a configuration change would affect aggregate capacity.

## Safety considerations

Use telemetry and read-only inspection first. Do not terminate database
sessions, change pool/database limits, or restart workloads without explicit
approval and a rollback plan. This document is a reference runbook, not an
automated instruction set.
