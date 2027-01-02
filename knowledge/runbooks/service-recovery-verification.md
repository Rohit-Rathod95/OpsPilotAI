# Service Recovery Verification

## Purpose

Define evidence-based checks to confirm that an approved recovery restored
service behavior without causing secondary failures.

The OpsPilot demo's PaymentService simulates payment results and stores its
"database availability" in process memory. Its recovery checks do not prove
that a production service or real payment database recovered.

## Symptoms

- Health, readiness, or customer-facing errors continue after a reported fix.
- The service appears healthy on one instance but not across the fleet.
- Error rates, latency, queue depth, or dependency saturation remain elevated.
- Recovery appears temporary or regresses under normal traffic.

## Possible causes

- Change has not reached every instance or configuration source.
- Dependency connectivity is only partially restored.
- In-flight work or queued requests are still failing.
- A secondary bottleneck remains after the original issue was fixed.
- Health checks use a different dependency or route than the failing operation.
- The demo in-memory flag was restored, which tests only simulated behavior.

## Required evidence

Use the approved change/incident reference, affected service and instances,
recovery time in UTC, pre/post health and readiness results, error rate and
latency, dependency telemetry, and a safe representative request if
authorized. Remove credentials and customer/payment data from shared
evidence.

## Diagnostic procedure

1. Confirm the recovery change was approved and identify its expected effect
   and rollback criteria.
2. Check liveness and readiness separately on representative instances using
   bounded read-only requests.
3. Compare error rate, latency, saturation, and dependency health against the
   established baseline, not just a single successful probe.
4. Verify the original failure mode is resolved with a low-risk request
   approved for the environment. Avoid generating real business transactions.
5. Confirm monitoring alerts clear and remain clear for the service's
   normal observation window.
6. In the demo, check `/api/health`, `/api/health/live`, and
   `/api/health/ready`. These reflect the in-memory simulation only; the
   readiness route reports unavailable when its simulated flag is down.

## Recommended remediation

- If evidence is mixed, keep the incident open and ask the service/dependency
  owner to diagnose before further changes.
- If recovery regresses, follow the incident's approved rollback or mitigation
  decision; do not initiate an automatic restart or rollback.
- Record any residual risk and monitor it under the incident owner.
- Use the demo's `POST /api/simulation/database/up` only for an explicitly
  approved local Development exercise; it changes an in-memory test flag and
  is not a production recovery action.

## Verification procedure

Confirm all of the following over the agreed observation window:

- Liveness and readiness meet the service's documented expectations.
- The original safe representative request succeeds with expected status and
  latency.
- Error rate and dependency/pool saturation are within baseline.
- All relevant instances and monitoring targets agree.
- No new data-integrity, retry, or queue backlog symptoms appear.

For the demo, a successful `GET /api/health` after restoring the local
simulation flag confirms only the demo state. Do not send a payment `POST`
unless an authorized test explicitly permits creating a simulated payment
response.

## Escalation conditions

Escalate if the original symptoms persist or recur, data integrity is
uncertain, only some instances recover, or operational metrics remain outside
the agreed limits. Hand off the evidence and residual risks to the incident
owner.

## Safety considerations

Recovery verification is not authorization to modify production. Prefer
read-only health and telemetry checks, obtain approval for any test request
that changes state, and never treat demo simulation results as proof of
production recovery.
