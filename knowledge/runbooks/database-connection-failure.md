# Database Connection Failure

## Purpose

Provide a safe, evidence-led way to investigate application symptoms that may
be caused by a database connection failure.

The OpsPilot `PaymentService` is a demo. Its "database" is an in-memory
availability flag used to simulate healthy and unavailable states; it does not
connect to a real payment database. A simulated outage makes the health and
readiness endpoints report unhealthy and causes payment requests to return
HTTP 503.

## Symptoms

- Requests that depend on persistence fail or time out.
- Readiness checks fail while process liveness remains healthy.
- Applications log connection refusal, authentication, TLS, DNS, timeout, or
  pool-acquisition errors.
- In the demo only, `GET /api/health` returns HTTP 503 with
  `databaseStatus: "Unavailable"` after the simulated flag is set down.

## Possible causes

- Database host, port, DNS, or network path is unavailable.
- Credentials, database name, TLS settings, or certificate trust are invalid.
- Database capacity is exhausted or connections are being held too long.
- A database failover or maintenance event is in progress.
- Application configuration or secret rotation has left instances with stale
  settings.
- In the demo, the local simulation flag is down; this does not establish that
  any real database has failed.

## Required evidence

Collect the affected service and environment, incident start time in UTC,
correlation/request IDs, affected operation, status codes, sanitized exception
type and message, and whether the issue is intermittent or universal. Gather
database-side availability and connection metrics only through approved
monitoring. Never paste passwords, connection strings, tokens, or customer
data into tickets or chat.

## Diagnostic procedure

1. Confirm the application instance and environment using approved service
   inventory; do not infer production hostnames from this demo.
2. Check process liveness separately from dependency readiness. For the demo,
   `GET /api/health/live` is process-only, `GET /api/health/ready` checks its
   simulated flag, and `GET /api/health` reports the combined demo state.
3. Compare failures across instances and operations. Identify whether logs
   point to DNS, TCP connectivity, authentication, TLS, timeout, or pool
   acquisition.
4. Correlate timestamps with approved database and network monitoring. Verify
   configuration through the normal secret/configuration management workflow;
   do not print secret values.
5. In a local Development demo, `GET /api/logs?limit=20` is available for
   simulated operational logs. The endpoint is not exposed outside
   Development.

## Recommended remediation

- Route the evidence to the database or platform owner when the failure is
  confirmed outside the application.
- Correct verified DNS, networking, TLS, credential, or configuration issues
  through the normal reviewed change process.
- If capacity or failover is suspected, coordinate with the database owner
  before changing connection limits or workload.
- Do not restart services, rotate credentials, fail over, or alter database
  state solely on the basis of this runbook.

## Verification procedure

After an approved change, recheck liveness and readiness, then confirm the
original operation succeeds using an approved low-risk test and that error
rates and connection metrics return to expected levels. For the demo, verify
`GET /api/health` and `GET /api/health/ready`; these validate only the
in-memory simulation state, not a database connection.

## Escalation conditions

Escalate to the on-call application and database/platform owners if failures
persist across instances, affect data integrity, involve suspected credential
exposure, or coincide with failover, backup, or replication concerns. Follow
the incident severity and data-handling procedures.

## Safety considerations

Treat this as reference knowledge, not an executable procedure. Use
read-only checks first and obtain explicit approval before state-changing
actions. The demo's `POST /api/simulation/database/up` and
`POST /api/simulation/database/down` routes change only a Development
in-memory flag; they are test controls, not database recovery tools.
