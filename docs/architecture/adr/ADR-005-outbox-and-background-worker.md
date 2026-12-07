# ADR-005: Outbox and Background Worker

## Status

**Proposed** — not Accepted.

## Context

Critical Audit is written in the source transaction. Integration Events may drive Activity, in-app Notification and e-mail delivery. The API must not publish before commit or lose messages when a process stops.

## Decision

Propose transactional Outbox: source state, critical Audit and Outbox row are committed atomically. An ASP.NET Core BackgroundService lives in a separate logical Background project/responsibility, starts in the API process initially, and dispatches only committed rows. Delivery is at-least-once; consumers must be idempotent. E-mail provider is an external adapter with provider/scope TBD.

## Alternatives

- Direct publish inside HTTP request can publish for a transaction that later rolls back or lose a message after commit.
- A separate Worker process at launch provides process isolation but adds deployment/operations before scale or SLO needs are known.
- Synchronous e-mail delivery couples transaction latency and success to an external provider.

## Consequences

- Outbox storage and publisher add state and retry behavior to operate.
- Phase 4 spike tests now cover retry/backoff, duplicate DB-consumer handling, terminal Failed retention, lease recovery, and atomic multi-worker claim for selected cases. Production poison-message operations, telemetry, and long-call lease behavior remain to be defined.
- Worker shares process resources with API initially while remaining a separate logical project; it can move to a separate process without changing domain ownership or event contracts. The hosted runtime lifecycle remains unvalidated.
- E-mail failures delay delivery but do not roll back accepted Invitations or other committed domain changes.

## Evidence

- [OutboxReliabilityTests.cs](../../../architecture-validation/tests/Validation.Postgres.IntegrationTests/OutboxReliabilityTests.cs): all seven Phase 4 methods cover atomic visibility/rollback, parallel claims, duplicate consumer effect, crash/lease recovery, redelivery after publish, and retry/terminal failure.
- [RevokeMembershipTests.cs](../../../architecture-validation/tests/Validation.Postgres.IntegrationTests/RevokeMembershipTests.cs): successful workflow and rollback tests include Audit/Outbox writes in the source transaction.
- The tested publisher is a fake and `OutboxDispatcher` runs one iteration; these tests do not validate a hosted BackgroundService lifecycle, a real provider, external idempotency, lease renewal, production telemetry, or exactly-once delivery. Delivery is at-least-once. See the [Evidence Matrix](../validation/evidence-matrix.md).

