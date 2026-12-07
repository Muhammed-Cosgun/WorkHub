# ADR-001: Architecture Style and Deployment

## Status

**Proposed** — not Accepted.

## Context

WorkHub needs secure tenant isolation, reliable cross-aggregate workflows, testable domain rules and a maintainable MVP. Domain decisions define bounded contexts and several same-transaction invariants. No evidence currently requires independently deployable services.

## Decision

Propose a Modular Monolith deployment. Use DDD for domain boundaries, pragmatic Clean/Onion dependency direction inside modules, Ports & Adapters where an external or module boundary needs isolation, and Vertical Slice where it helps organize Application features. Use React + TypeScript, ASP.NET Core, REST/OpenAPI, EF Core and PostgreSQL as the approved technology direction. The Background worker is a separate logical project/responsibility and starts in the API process; an independent process is deferred.

## Alternatives

- A simple layered monolith is less setup but has weaker enforcement against domain/framework coupling and module leakage.
- A vertical-slice-only backend can organize features but does not define dependency direction or bounded contexts; it is therefore a complementary organization technique, not a replacement.
- Microservices add network consistency and operations without a stated MVP need and complicate current atomic workflows.

## Consequences

- One backend release can evolve with explicit module ownership and no distributed transactions.
- Application Orchestration, module contracts and transaction boundaries require discipline.
- Background work initially shares API process resources; a separate process remains a future deployment option.
- Technology decisions remain recorded as Proposed until implementation constraints and team capability are confirmed.

## Evidence

- [RevokeMembershipTests.cs](../../../architecture-validation/tests/Validation.Postgres.IntegrationTests/RevokeMembershipTests.cs): `DbContext_registration_is_scoped_to_one_instance`, `Successful_workflow_commits_all_module_changes_visible_to_independent_context`, and rollback theory `Injected_failure_rolls_back_every_write_visible_to_independent_context` support the shared-process/shared-transaction feasibility in the spike.
- [MembershipAssignmentConcurrencyTests.cs](../../../architecture-validation/tests/Validation.Postgres.IntegrationTests/MembershipAssignmentConcurrencyTests.cs): the Assignment-first and Revoke-first tests validate selected PostgreSQL lock interleavings.
- [BoundaryTests.cs](../../../architecture-validation/tests/Validation.ArchitectureTests/BoundaryTests.cs): `Modules_and_orchestration_do_not_reference_persistence_or_orm` checks selected assembly boundaries.
- [OutboxReliabilityTests.cs](../../../architecture-validation/tests/Validation.Postgres.IntegrationTests/OutboxReliabilityTests.cs): `Two_workers_claim_distinct_messages_in_parallel_without_holding_publish_transaction` tests the spike dispatcher, not co-hosted BackgroundService deployment.
- See the [Evidence Matrix](../validation/evidence-matrix.md). The Phase 1–4 record reports 36 passed; no API Host, production deployment, or full modularity test exists.

