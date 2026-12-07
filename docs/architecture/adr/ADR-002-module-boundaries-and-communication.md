# ADR-002: Module Boundaries and Communication

## Status

**Proposed** — not Accepted.

## Context

The domain model distinguishes Identity & Access, Organization & Membership, Project & Work Management, Collaboration and Audit. RevokeMembership and Task assignment require synchronous coordination and one transaction; asynchronous events cannot enforce their invariants.

## Decision

Propose one application module per bounded context, with separate Domain and Application assemblies for major contexts. Modules expose Application-level queries/commands and event contracts, and exclusively write their own tables. Cross-module workflows live in HTTP-independent Application Orchestration and call module contracts inside the shared transaction. Domain Events stay within the source context; Integration Events use Outbox after commit. MVP persistence uses one scoped `WorkHubDbContext` in the single `WorkHub.Persistence` project; mappings and write adapters are organized by module. The worker is a separate logical project/host responsibility but starts in the API process.

## Alternatives

- Direct module-to-module table access reduces call plumbing but violates data ownership and creates hidden coupling.
- Direct Organization ↔ Work Management calls create a dependency cycle; an outer coordinator calls both contracts instead.
- Asynchronous revoke cleanup cannot guarantee that revoked Memberships have no open Task assignments at commit.

## Consequences

- Module boundaries remain visible even though the database and process are shared.
- Transaction coordination must preserve module ownership and avoid module-specific persistence types in workflow code. Selected single-DbContext workflows and atomic rollback have been tested in the spike; complete table-write ownership has not.
- Cross-module contract changes require coordinated review. Multiple-DbContext shared-transaction behavior remains untested and is not the MVP direction.

## Evidence

- [RevokeMembershipTests.cs](../../../architecture-validation/tests/Validation.Postgres.IntegrationTests/RevokeMembershipTests.cs): `Successful_workflow_commits_all_module_changes_visible_to_independent_context` and `Injected_failure_rolls_back_every_write_visible_to_independent_context` validate selected cross-module atomic writes/rollback.
- [MembershipAssignmentConcurrencyTests.cs](../../../architecture-validation/tests/Validation.Postgres.IntegrationTests/MembershipAssignmentConcurrencyTests.cs), [OwnerInvitationConcurrencyTests.cs](../../../architecture-validation/tests/Validation.Postgres.IntegrationTests/OwnerInvitationConcurrencyTests.cs), and [AuthorizationConcurrencyTests.cs](../../../architecture-validation/tests/Validation.Postgres.IntegrationTests/AuthorizationConcurrencyTests.cs) validate selected contract-orchestrated concurrency scenarios.
- [OutboxReliabilityTests.cs](../../../architecture-validation/tests/Validation.Postgres.IntegrationTests/OutboxReliabilityTests.cs): `Outbox_and_business_audit_writes_are_invisible_to_worker_until_transaction_commit` validates commit visibility for one selected event flow.
- These tests do not prove every bounded context, all module cycles, production module table ownership, or actual API-to-Orchestration invocation. See the [Evidence Matrix](../validation/evidence-matrix.md); the current test record is 36 passed and was not rerun during reconciliation.

