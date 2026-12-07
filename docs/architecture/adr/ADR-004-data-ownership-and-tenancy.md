# ADR-004: Data Ownership and Tenant Isolation

## Status

**Proposed** — not Accepted.

## Context

WorkHub uses a shared PostgreSQL database/schema. Domain invariants require tenant-aware composite relations and same-transaction membership/task changes. RLS is not required for MVP.

## Decision

Propose module-owned table writes, tenant-aware application queries, composite organization_id foreign keys, unique `(organization_id,user_id)` Membership, and a DB constraint for at most one active Owner. Application transaction protocols enforce at least one active Owner and Membership status rules. RLS is deferred. For MVP, use one scoped `WorkHubDbContext` in the single `WorkHub.Persistence` project, with mapping and write adapters organized by bounded context. Cross-module workflows use Application Orchestration and a shared transaction boundary. This choice aligns with the single-context spike evidence; it does not claim that the multiple-context alternative is unworkable.

The evaluated alternatives are:

1. **Multiple module-scoped DbContexts sharing one connection and transaction (not selected for MVP).** Preserves separate EF models. Coordinator opens one connection/transaction; each context must enlist and avoid independent commit. Context enlistment and SaveChanges lifetimes are more complex; this alternative has not been prototyped.
2. **One scoped application DbContext with module-owned configurations/repositories (selected for MVP).** Simplifies shared connection, transaction and rollback. Central model can weaken module ownership; private context access, module adapters, coordinated migration ownership and production architecture tests must prevent cross-module table access.

## Alternatives

- Separate database/schema per module conflicts with the approved shared database/schema direction and complicates required atomic workflows.
- RLS as a mandatory first-release boundary is not required by the approved MVP direction; it may be reconsidered as defense-in-depth later.
- Direct reads of another module's tables would undermine ownership even if the schema is shared.

## Consequences

- Composite FKs provide write-side tenant referential integrity; application query scope is still required to prevent read leakage.
- The single-DbContext approach has been prototyped for selected Organization/Membership, Work Management, Audit and Outbox workflows, including rollback, and is selected as the MVP topology. The multiple-DbContext/shared-transaction alternative has not been prototyped or experimentally compared. Production migrations and complete module write ownership remain unvalidated.
- Cross-module schema constraints couple migrations and need coordinated module-owner review.
- The exact transaction coordinator API must not expose DbContext or EF entity types.

## Evidence

- [TenantIsolationTests.cs](../../../architecture-validation/tests/Validation.Postgres.IntegrationTests/TenantIsolationTests.cs): `Composite_tenant_foreign_keys_reject_cross_tenant_inserts_and_updates`, `Membership_unique_constraints_are_tenant_scoped_and_allow_only_one_active_owner`, `Tenant_queries_and_commands_do_not_expose_or_mutate_other_organization_records`, `Revoked_membership_preserves_history_but_cannot_make_new_changes_and_is_tenant_scoped`, and `Tenant_and_global_security_audit_records_are_separately_constrained_and_queried` cover the listed relationships and query paths.
- [OwnerInvitationConcurrencyTests.cs](../../../architecture-validation/tests/Validation.Postgres.IntegrationTests/OwnerInvitationConcurrencyTests.cs): `Concurrent_owner_transfers_serialize_and_recheck_current_owner_role` covers a selected owner-transfer race.
- [OutboxReliabilityTests.cs](../../../architecture-validation/tests/Validation.Postgres.IntegrationTests/OutboxReliabilityTests.cs): `Outbox_and_business_audit_writes_are_invisible_to_worker_until_transaction_commit` and `Transaction_rollback_removes_business_audit_and_outbox_writes` support selected shared-transaction behavior.
- Authentication principal binding, all production query paths, RLS, all-write ownership, schema migrations, Organization creation plus initial Owner, and the multiple-DbContext alternative remain untested. See the [Evidence Matrix](../validation/evidence-matrix.md).

