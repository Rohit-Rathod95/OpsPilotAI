# HTTP 500 and 503 Errors

## Purpose

Help distinguish application faults from temporary service unavailability
without assuming that a status code alone identifies the cause.

In the OpsPilot demo, the payment route returns HTTP 503 when its in-memory
database-availability flag is down. It does not exercise a real payment
database. The demo does not intentionally produce a general HTTP 500 for this
scenario.

## Symptoms

- HTTP 500 responses indicate that a request encountered an unhandled or
  otherwise server-side application failure.
- HTTP 503 responses indicate that the service cannot currently serve the
  request, but the cause may be dependency unavailability, overload,
  maintenance, or an explicit application decision.
- Errors may be limited to one route, one instance, or one dependency.

## Possible causes

- Application exception, regression, or invalid configuration.
- An unavailable dependency, including a database or downstream service.
- Resource pressure, queueing, or connection-pool exhaustion.
- A planned maintenance response or health/readiness policy.
- In the demo, a deliberately changed in-memory database flag causes payment
  and readiness failures with HTTP 503.

## Required evidence

Capture status code, route and method, UTC timestamp, request/correlation ID,
affected instance and environment, sanitized response body, and matching
application/dependency telemetry. Compare request volume, latency, error
rates, deployment/change history, and health signals. Remove personal,
payment, credential, and other sensitive data before sharing evidence.

## Diagnostic procedure

1. Determine the affected route and whether the error is consistent or
   transient. A 500 and a 503 require different evidence; do not treat them as
   interchangeable.
2. Check process liveness and dependency readiness separately.
3. Compare the same read-only health request across instances and correlate
   failures with application logs and dependency metrics.
4. Inspect the sanitized exception category, trace, and recent reviewed
   deployment/configuration changes. Do not expose raw stack traces publicly.
5. In the Development demo, inspect `GET /api/health`, `/api/health/live`,
   `/api/health/ready`, and, if needed, `GET /api/logs?limit=20`. Its payment
   endpoint returns 503 only when the simulation flag is unavailable.

## Recommended remediation

- For a reproducible 500, have the application owner diagnose the exception
  and use the standard reviewed deployment or configuration process.
- For a 503, identify whether the response is intentional and investigate
  readiness, dependency, capacity, and maintenance signals before acting.
- Follow the owning team's incident process; do not suppress alerts or retry
  aggressively without an approved retry policy.
- Do not restart, roll back, change traffic, or alter dependency state without
  explicit authorization.

## Verification procedure

After an approved fix, verify the previously failing route with a safe,
authorized request; confirm status and latency, health/readiness, and error
rate across relevant instances. In the demo, read-only health checks validate
only the simulator. A payment POST creates a simulated payment record in the
response and must only be used as an authorized test.

## Escalation conditions

Escalate when errors are sustained, affect multiple routes or instances,
coincide with data-integrity concerns, or exceed the service's incident
thresholds. Include correlation IDs and sanitized evidence.

## Safety considerations

This runbook is reference material, not executable remediation. Prefer
read-only checks. Do not issue production requests that create or change
business data without approval. The demo's simulation routes are
Development-only controls and must not be used as production remediation.
