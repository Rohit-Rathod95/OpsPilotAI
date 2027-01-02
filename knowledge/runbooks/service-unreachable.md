# Service Unreachable

## Purpose

Separate a service-process failure from network, routing, listener, or
monitoring-target problems.

OpsPilot's `PaymentService` is represented by a local demo web service. The
monitoring registry currently targets `http://localhost:5090/`, while the
DemoService launch profile uses `http://localhost:5276/` for HTTP and
`https://localhost:7103/` for HTTPS. This existing port mismatch can make the
demo appear unreachable; use the actual configured launch URL and do not
silently change production monitoring configuration.

## Symptoms

- Connection refused, DNS failure, TLS handshake failure, or request timeout.
- Health checks fail from one caller or network location but succeed from
  another.
- The process may be running but not listening on the expected interface or
  port.
- A timeout may indicate routing or a stalled service; it is not proof that
  the process is stopped.

## Possible causes

- Service process stopped, unhealthy, or not bound to the expected address.
- Wrong host, port, protocol, DNS record, route, firewall, or proxy setting.
- TLS certificate or trust-chain mismatch.
- Network segmentation or a dependency delay.
- Stale monitoring target or launch-profile mismatch.
- In the local demo, the configured target port (5090) differs from its
  launch-profile default (5276).

## Required evidence

Record source and destination environment, target URL with secrets/query
parameters removed, UTC failure time, exact client error category, DNS result,
protocol/port, TLS error details without private key material, and results
from authorized independent probes.

## Diagnostic procedure

1. Verify the target identity and expected endpoint/port in approved service
   inventory. Do not assume the demo's localhost settings represent deployed
   infrastructure.
2. From an authorized host, perform a bounded read-only request to the
   approved liveness endpoint. Compare results from the application host and
   an approved monitoring location.
3. Distinguish name-resolution, TCP connection, TLS handshake, HTTP response,
   and timeout failures.
4. Confirm process/listener status through approved platform observability;
   do not access hosts or networks outside your authorization.
5. For the demo, the default launch profile is `http://localhost:5276`.
   Check its health at `/api/health/live`; correct any local monitoring target
   only as an explicit, reviewed configuration change.

## Recommended remediation

- Correct only the verified endpoint, DNS, route, listener, or certificate
  issue through the normal configuration/change process.
- If the process is unhealthy, involve its owner and follow the approved
  incident procedure.
- Do not restart the process, open firewall access, change DNS, or bypass TLS
  validation without explicit authorization.

## Verification procedure

After an approved correction, repeat bounded liveness requests from the
affected caller and monitoring location. Confirm expected protocol, TLS
validation, latency, and monitoring recovery; separately verify dependency
readiness.

## Escalation conditions

Escalate if the service remains unreachable from multiple authorized
locations, if unexpected routes or certificate changes are observed, or if
the incident affects customer traffic or a security boundary.

## Safety considerations

This runbook is reference knowledge and does not authorize network changes.
Do not probe external or unapproved hosts, disable certificate validation, or
perform state-changing recovery actions without approval.
