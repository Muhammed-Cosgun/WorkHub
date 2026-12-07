# WorkHub Architecture Validation — Evidence Matrix

## Review summary

The result below is the Phase 4 execution record already present in the spike README and was previously run on this checkout. It is not a new execution from this documentation-reconciliation task:

- `dotnet build Validation.sln`: succeeded, **0 warnings / 0 errors**.
- `dotnet test Validation.sln --no-build`: succeeded, **36 passed / 0 failed / 0 skipped** — **32 PostgreSQL integration cases** and **4 architecture cases**.
- The integration fixture starts PostgreSQL 16 through Testcontainers. The test collection disables parallel execution and recreates its isolated database. The test count includes expanded theories: Phase 1 (7), Phase 2A (2), Phase 2B (3), Phase 2C (8), Phase 3 (5), Phase 4 (7), and architecture tests (4).

These totals show that the test suite ran successfully; they do not mean every ADR behavior or production quality attribute was tested. Phase 1–4 are isolated validation code, not the WorkHub production API or deployment.

ADR-003 has been narrowed to the directly tested assembly/contract constraints and is **Accepted** for that scope only. ADR-001, ADR-002, ADR-004, ADR-005, ADR-006, ADR-007 and ADR-008 remain **Proposed**. These statuses do not imply validation of broader or production behavior. The Technical Foundation selects one scoped `WorkHubDbContext` for MVP; this is a design decision, while the spike is evidence only for selected transaction scenarios.

## Evidence matrix

### ADR-001 — Architecture Style and Deployment

| Aspect | Assessment |
|---|---|
| Decision | Modular Monolith deployment, DDD bounded contexts, Clean/Onion dependency direction inside modules, Ports & Adapters at selected boundaries, Vertical Slice where useful; separate logical Background project running in the API process initially. |
| Test evidence | [RevokeMembershipTests.cs](../../../architecture-validation/tests/Validation.Postgres.IntegrationTests/RevokeMembershipTests.cs): `DbContext_registration_is_scoped_to_one_instance`, `Successful_workflow_commits_all_module_changes_visible_to_independent_context`, `Injected_failure_rolls_back_every_write_visible_to_independent_context`; [BoundaryTests.cs](../../../architecture-validation/tests/Validation.ArchitectureTests/BoundaryTests.cs): `Modules_and_orchestration_do_not_reference_persistence_or_orm`. Cross-module examples: [MembershipAssignmentConcurrencyTests.cs](../../../architecture-validation/tests/Validation.Postgres.IntegrationTests/MembershipAssignmentConcurrencyTests.cs) (`Assignment_first_commits_then_revoke_clears_assignment_and_revokes_membership`); [OwnerInvitationConcurrencyTests.cs](../../../architecture-validation/tests/Validation.Postgres.IntegrationTests/OwnerInvitationConcurrencyTests.cs) (`Concurrent_owner_transfers_serialize_and_recheck_current_owner_role`); [OutboxReliabilityTests.cs](../../../architecture-validation/tests/Validation.Postgres.IntegrationTests/OutboxReliabilityTests.cs) (`Outbox_and_business_audit_writes_are_invisible_to_worker_until_transaction_commit`). |
| Proven | A single process/project set can coordinate the tested module contracts through one scoped DbContext and one PostgreSQL transaction; tested failures roll back. Compiled module/orchestration assemblies do not reference Persistence/EF directly. |
| Not proven | Production modularity over time, module ownership at scale, actual ASP.NET API + BackgroundService co-hosting, independent deployability, team autonomy, runtime scale, or benefits over a layered monolith in production. No production API/worker host exists in the spike. |
| Technical risk | **Medium.** A modular monolith can degrade into a coupled codebase if persistence ownership and module dependency checks are not enforced; one central DbContext can make cross-module access easy. Same-process workers can compete with API traffic. |
| Readiness recommendation | **Proposed.** Keep deployment/runtime choice Proposed until the API/host exists and module boundaries are enforced in the real solution. The validation supports feasibility, not production operating characteristics. |

### ADR-002 — Module Boundaries and Communication

| Aspect | Assessment |
|---|---|
| Decision | Bounded contexts own their write surfaces; cross-module workflows are HTTP-independent Application Orchestration using module contracts and the shared transaction; invariant-critical coordination is synchronous, derived work is delivered as post-commit Integration Events. |
| Test evidence | `RevokeMembershipTests.Successful_workflow_commits_all_module_changes_visible_to_independent_context` and `Injected_failure_rolls_back_every_write_visible_to_independent_context`; both `MembershipAssignmentConcurrencyTests` methods; `OwnerInvitationConcurrencyTests.Concurrent_owner_transfers_serialize_and_recheck_current_owner_role` and `Duplicate_invitation_acceptance_is_serialized_idempotent_and_emits_one_outbox_event`; [AuthorizationConcurrencyTests.cs](../../../architecture-validation/tests/Validation.Postgres.IntegrationTests/AuthorizationConcurrencyTests.cs) methods `Invitation_first_authorizes_admin_before_owner_demotes_him` and `Role_change_first_commits_then_invitation_rechecks_membership_role_and_is_rejected`; [OutboxReliabilityTests.cs](../../../architecture-validation/tests/Validation.Postgres.IntegrationTests/OutboxReliabilityTests.cs) methods `Outbox_and_business_audit_writes_are_invisible_to_worker_until_transaction_commit` and `Transaction_rollback_removes_business_audit_and_outbox_writes`. |
| Proven | Selected revoke, assignment, ownership, invitation, authorization, and Outbox flows coordinate contracts; tested race orders observe updated Membership state; selected writes share one transaction. The Outbox worker cannot claim uncommitted events. |
| Not proven | Every bounded context's ownership, all cross-module calls/cycles, actual API-to-orchestrator invocation, complete Domain Event versus Integration Event policy, all event schemas/versioning, and boundaries under parallel team development. The spike contains only a subset of the proposed contexts. |
| Technical risk | **Medium.** Transaction orchestration and module contracts can couple modules; central persistence adapters can bypass conceptual table ownership unless writes are restricted beyond compile-time references. |
| Readiness recommendation | **Proposed.** Evidence covers representative flows, not all modules or dependency paths. Keep Proposed until module contracts, write ownership, and event publication rules are implemented and enforced across the actual solution. |

### ADR-003 — Dependency Rules

| Aspect | Assessment |
|---|---|
| Decision | **Accepted narrow decision:** Domain has no EF Core/ASP.NET Core/Npgsql references; selected module contract and Orchestration assemblies have no direct Persistence/EF/Npgsql references; `ITenantWorkStore` methods carry `organizationId` first and do not expose the tested persistence/domain entities; Audit reads separate tenant-scoped and global queries. |
| Test evidence | [BoundaryTests.cs](../../../architecture-validation/tests/Validation.ArchitectureTests/BoundaryTests.cs): `Domain_has_no_infrastructure_or_web_framework_references`, `Modules_and_orchestration_do_not_reference_persistence_or_orm`, `Tenant_work_data_contracts_require_organization_scope_and_do_not_expose_orm_entities`, `Audit_contracts_separate_tenant_scoped_and_global_queries`. |
| Proven | Compiled Domain has no EF Core, ASP.NET Core, or Npgsql reference. Current module contract and Orchestration assemblies have no direct Persistence/EF/Npgsql reference. Tested Work Management contracts require organization scope and return no domain ORM entities. |
| Not proven | A complete dependency graph for a real Presentation/API Host; Clean/Onion layering as a whole; Presentation → Application → Domain enforcement; Infrastructure adapter direction; module cycles; all public contracts/future files; or production assembly enforcement. Work Management and Audit checks are targeted, not general scans of all contracts. |
| Technical risk | **Low–medium.** Current checks are useful but narrow. A developer can introduce new module-to-module coupling or a new untested contract without failing the current boundary suite. |
| Readiness recommendation | **Accepted — narrow scope only.** ADR-003 now states only the exact tested constraints. Its status is not evidence that Clean/Onion principles or production architecture have been implemented. Port the checks to production assemblies and expand them before claiming broader enforcement. |

### ADR-004 — Data Ownership and Tenant Isolation

| Aspect | Assessment |
|---|---|
| Decision | Shared PostgreSQL database/schema; module-owned table writes; tenant-aware application queries and composite tenant relations; `(organization_id,user_id)` membership uniqueness; at most one active Owner DB constraint plus transactional Owner lifecycle; RLS not required for MVP. Current Technical Foundation selects one scoped `WorkHubDbContext` in `WorkHub.Persistence`, with module-based mapping and write adapters. |
| Test evidence | [TenantIsolationTests.cs](../../../architecture-validation/tests/Validation.Postgres.IntegrationTests/TenantIsolationTests.cs): `Composite_tenant_foreign_keys_reject_cross_tenant_inserts_and_updates`, `Membership_unique_constraints_are_tenant_scoped_and_allow_only_one_active_owner`, `Tenant_queries_and_commands_do_not_expose_or_mutate_other_organization_records`, `Revoked_membership_preserves_history_but_cannot_make_new_changes_and_is_tenant_scoped`, `Tenant_and_global_security_audit_records_are_separately_constrained_and_queried`; owner/revoke evidence in `OwnerInvitationConcurrencyTests.Concurrent_owner_transfers_serialize_and_recheck_current_owner_role`, both assignment/revoke race methods, and `OutboxReliabilityTests.Outbox_and_business_audit_writes_are_invisible_to_worker_until_transaction_commit`. |
| Proven | PostgreSQL rejects cross-tenant INSERT/UPDATE for tested Task→Project, Task→Membership, Comment→Task, Comment→Membership, and tenant Audit→Membership relations. Tenant-filtered Work Management reads/writes fail closed for tested paths. Same-tenant duplicate Membership and second active Owner are rejected; one user can have memberships in two organizations. Historical Comment and Done assignee survive revoke; open assignments are cleared. Tenant/global Audit row shapes and queries are separated. |
| Not proven | All application query paths, trusted authentication principal→User→Membership binding, API authorization, RLS, module write ownership beyond the tested adapters, migrations/evolution, Organization creation plus first Owner, all Owner invariant interleavings, production data scale, or every tenant-bearing relation in the proposed domain. A single test's filtered unique index enforces **at most one** active Owner; transactional tests cover selected transfers, not universal exactly-one enforcement. |
| Technical risk | **High.** Tenant leakage remains possible in untested query paths or if caller-supplied organization/actor IDs are trusted. Shared schema couples module migrations. A central DbContext can bypass logical ownership. |
| Readiness recommendation | **Proposed.** Tenant FK/query evidence is useful, but the trusted identity boundary and complete query surface are absent. The MVP DbContext topology is now selected in the Technical Foundation; ADR-004 remains Proposed because all query paths, write ownership, migrations and identity binding are not validated. RLS is deferred, not validated or ruled out for future defense-in-depth. |

### ADR-005 — Outbox and Background Worker

| Aspect | Assessment |
|---|---|
| Decision | Transactional Outbox with critical Audit/source writes in one transaction; separate logical Background project with ASP.NET Core BackgroundService running in the API process initially; post-commit publication; at-least-once delivery and idempotent consumers. |
| Test evidence | [OutboxReliabilityTests.cs](../../../architecture-validation/tests/Validation.Postgres.IntegrationTests/OutboxReliabilityTests.cs): all seven methods — `Outbox_and_business_audit_writes_are_invisible_to_worker_until_transaction_commit`, `Transaction_rollback_removes_business_audit_and_outbox_writes`, `Two_workers_claim_distinct_messages_in_parallel_without_holding_publish_transaction`, `Concurrent_duplicate_delivery_has_one_logical_consumer_effect`, `Worker_crash_after_claim_is_recovered_after_lease_and_old_claim_token_is_fenced`, `Crash_after_publish_before_complete_retries_delivery_but_consumer_effect_is_idempotent`, `Provider_failures_use_exponential_backoff_and_terminal_failed_state`; plus Phase 1's `Successful_workflow_commits_all_module_changes_visible_to_independent_context` and rollback theory. |
| Proven | Committed-row visibility, rollback, short `SKIP LOCKED` claims, two workers on separate scopes/PIDs claiming distinct rows, token fencing, lease expiry recovery, provider failure backoff/terminal retention, and duplicate consumer EventId handling with marker + sample DB side effect in one transaction. Crash after publish is correctly modeled as redelivery, not exactly-once. |
| Not proven | Actual hosted BackgroundService lifecycle, real email/provider/network durability, process/host shutdown and restart, long publish and lease renewal, back-pressure/load, operational replay/alerting, production logging/correlation, or exactly-once external side effects. Fake publisher tests are not evidence about provider behavior. |
| Technical risk | **Medium–high.** A publish lasting beyond the lease can cause concurrent redelivery. The provider-success/Outbox-completion gap necessarily allows duplicates. Failed rows need operational visibility and handling. |
| Readiness recommendation | **Proposed.** The delivery/claim mechanics are strongly supported in the spike, but the ADR also commits to an unimplemented hosted worker and unspecified external provider. Consider splitting tested Outbox semantics from runtime/provider operations before acceptance. |

### ADR-006 — REST and OpenAPI Contract

| Aspect | Assessment |
|---|---|
| Decision | REST/OpenAPI endpoints; API Host translates HTTP and invokes Application contracts; OpenAPI describes auth, tenant scope, role rules, state transitions, and errors. |
| Test evidence | No direct REST, OpenAPI, API Host, endpoint, or generated-client tests exist. `AuthorizationConcurrencyTests` exercises application invitation authorization workflows only; it is indirect evidence for the domain/application policy, not an API contract. |
| Proven | No API contract behavior. Application workflows reject selected unauthorized invitation/role scenarios and tenant-scoped data operations fail closed in the application spike. |
| Not proven | HTTP methods/status codes/error schema, request validation, API version compatibility, auth middleware, route tenant binding, OpenAPI correctness, TypeScript generation, client/server compatibility, or HTTP retry/idempotency semantics. |
| Technical risk | **High.** Client/server drift and transport-layer authorization gaps are not covered; API request tenant identifiers could be mishandled without principal-bound resolution. |
| Readiness recommendation | **Proposed.** No API implementation exists to validate this decision. |

### ADR-007 — Technology Stack

| Aspect | Assessment |
|---|---|
| Decision | React + TypeScript; ASP.NET Core; REST/OpenAPI; EF Core with one scoped `WorkHubDbContext`; PostgreSQL; separate logical Background project in the API process initially; no external Identity Provider selected. |
| Test evidence | Build and PostgreSQL Testcontainers suite compile/run .NET 10.0.404, EF Core 10.0.15, Npgsql EF provider 10.0.3, PostgreSQL 16 (`postgres:16-alpine`). [PostgresFixture.cs](../../../architecture-validation/tests/Validation.Postgres.IntegrationTests/PostgresFixture.cs) starts `postgres:16-alpine`; [RevokeMembershipTests.cs](../../../architecture-validation/tests/Validation.Postgres.IntegrationTests/RevokeMembershipTests.cs) `DbContext_registration_is_scoped_to_one_instance` and [OutboxReliabilityTests.cs](../../../architecture-validation/tests/Validation.Postgres.IntegrationTests/OutboxReliabilityTests.cs) `Outbox_and_business_audit_writes_are_invisible_to_worker_until_transaction_commit` exercise the tested subset. No React or API Host project exists. |
| Proven | The pinned .NET/EF Core/Npgsql/PostgreSQL subset works together for the tested schema, transaction, lock, tenant constraint, and Outbox behaviors in this environment. |
| Not proven | React/TypeScript integration, ASP.NET Core hosting/auth, API/OpenAPI generation, production hosting/deployment, migration strategy, supported-version lifecycle, performance, operational support, or suitability for target team skills. |
| Technical risk | **Medium.** A successful spike validates compatibility for narrow scenarios, not long-term operational, cost, support, or client integration suitability. |
| Readiness recommendation | **Proposed.** Keep the entire stack ADR Proposed; its frontend and production hosting portions were not exercised. Narrowly record the tested package/runtime versions as spike evidence, not a final production commitment. |

### ADR-008 — Authentication and Browser Session

| Aspect | Assessment |
|---|---|
| Decision | **Proposed:** ASP.NET Core Identity with HttpOnly cookie for the first browser SPA; derive global UserId from the validated principal and resolve current Organization Membership server-side. |
| Test evidence | None in the Architecture Validation spike. The spike accepts actor identifiers as workflow inputs and does not implement an authentication principal, ASP.NET Core Identity, cookies, antiforgery or HTTP authorization. |
| Proven | No authentication/session behavior. Existing authorization concurrency tests prove selected application-level Membership checks only. |
| Not proven | Registration/login/logout, cookie flags and lifecycle, CSRF protection, trusted principal-to-User mapping, API authorization, browser origin/SameSite/CORS behavior, recovery or account lockout. |
| Technical risk | **High until tested.** An incorrect identity mapping or stale role authority could enable cross-user or cross-tenant access. |
| Readiness recommendation | **Proposed.** Treat the cookie design as the browser MVP proposal; implement Identity functional tests and verify deployment origin/antiforgery behavior before acceptance. |

## DbContext decision

The **single scoped `ValidationDbContext`** is experimentally supported for these tested workflows: DI resolves one instance in a scope; Organization/Membership, Work Management Task, Audit, and Outbox writes share one PostgreSQL transaction; injected failures roll back earlier writes; fresh independent contexts observe committed/rolled-back state; and the Phase 4 claim path commits its short transaction before publishing. Assignment/revoke and other races use separate DbContexts per competing transaction, which validates PostgreSQL row locking between workflows, not multiple DbContexts participating in one workflow transaction.

The multi-DbContext/shared-connection/shared-transaction alternative has **not been prototyped or experimentally compared**. The Technical Foundation selects one scoped DbContext for MVP because it minimizes connection enlistment and rollback coordination for required atomic cross-module workflows; the spike supports selected behaviors but does not prove every production path. Preserve module-owned configurations/contracts and restrict direct context/table access to Persistence; current architecture tests check spike assembly references and selected contracts, not all table-write ownership paths. Schema creation uses `EnsureCreated`; migration ownership/evolution remains unvalidated.

## Open decisions

1. **Authentication implementation:** ADR-008 proposes ASP.NET Core Identity and HttpOnly Cookie for the browser MVP. Cookie SameSite/origin configuration, session lifetime, recovery policy and functional validation remain open.
2. **Trusted actor resolution:** Resolve authenticated global User to the active Organization Membership server-side; never accept caller-supplied Membership identity as authority. The spike has no authentication principal.
3. **REST versioning and TypeScript generation:** Compatibility/versioning policy, OpenAPI client generation and release workflow.
4. **External email provider:** Vendor, retry semantics, idempotency support, delivery receipts, rate limits, and privacy/data-region requirements.
5. **Hosted BackgroundService lifecycle:** Host startup/readiness, polling cadence, graceful shutdown, process restart, and whether/when a separate worker process is needed.
6. **Lease renewal:** Whether long provider calls need heartbeat/lease extension, and how to fence an expired worker if the provider is still processing.
7. **Failed-message operations:** Dead-letter review, replay, redrive authorization, retention, operator workflow, and alert thresholds.
8. **Production observability:** Structured logs with EventId/ClaimId/correlation ID, metrics, traces, dashboards, SLOs, and alert ownership.
9. **RLS:** Whether PostgreSQL Row-Level Security is warranted as additional defense-in-depth after query surface and connection/tenant context are designed.
10. **Retention/deletion:** Outbox, Audit, Activity, comments, user/organization deletion, export, retention periods, and legal holds.

## Architectural risks not covered by the spike

- **Authentication:** No credential handling, session security, password storage, MFA, recovery, or authenticated-principal binding is implemented. Same-tenant actor substitution is not prevented by these tests.
- **Real API authorization:** Tests execute application workflows/contracts directly. They do not exercise HTTP routes, middleware, request tenant binding, response codes, or object-level authorization through an API.
- **Production deployment:** No API host, BackgroundService host, container/deployment setup, secrets, health/readiness probes, migration rollout, backup/restore, or disaster recovery has been validated.
- **Worker operations:** Fake provider and one-shot dispatcher only. No real provider timeouts, shutdown/restart, lease renewal, poison-message tooling, back-pressure, alerting, or external idempotency guarantee.
- **Performance/capacity:** No load, query-plan, index, queue-depth, contention, connection-pool, or large-tenant test. The 32 integration passes make no latency or throughput claim.
- **Architectural enforcement:** Four architecture tests are reflection/signature checks. They do not scan every dependency edge/cycle, verify all table ownership, or prove future changes will preserve boundaries.
- **Schema evolution:** Tests use `EnsureCreated`; migrations, backward-compatible deployment, data migration, and cross-module schema coordination are untested.

## ADR readiness recommendation

ADR-003 is **Accepted only for the exact test-backed constraints in its Decision section**. ADR-001, ADR-002, ADR-004, ADR-005, ADR-006, ADR-007 and ADR-008 remain Proposed. This Accepted status does not extend to Clean/Onion as a whole, the absent API boundary, or production assemblies.

**Documentation reconciliation:** `docs/architecture/README.md` now records the Phase 1–4 evidence and its boundaries instead of describing selected tests as unwritten. Global lock ordering/deadlock retry, production BackgroundService/provider behavior, and production observability remain untested and are still identified as open.
