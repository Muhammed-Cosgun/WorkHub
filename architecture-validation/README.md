# WorkHub Architecture Validation — Phases 1–4

> **Spike only:** This is an isolated architecture experiment, not the WorkHub production application. Its intentionally small domain and persistence code validates one shared EF Core `DbContext`, PostgreSQL transactions/rollback, module contracts, tenant boundaries, and Outbox reliability behavior. Do not treat its naming, schemas, failure hooks, dispatcher, or project layout as a production implementation template.

## Purpose and scope

`RevokeMembershipWorkflow` demonstrates that Organization/Membership, Work Management Task assignments, Audit, and Outbox writes can use one PostgreSQL transaction through one scoped `ValidationDbContext`. The workflow is independent of EF Core; a neutral `ITransactionCoordinator` port controls the transaction while module contract implementations share the scoped context.

Included: successful revoke and injected rollback points; independent-context commit/rollback checks; generic row-lock contention; Phase 2A assignment/revoke races; Phase 2B Owner-transfer and Invitation-acceptance races; Phase 2C role-change/Invitation-create races and invitation authorization checks; Phase 3 tenant composite foreign keys, tenant-scoped work queries/commands, revoked-member history, tenant/global Audit separation; Phase 4 atomic Outbox visibility, claim/lease, multiple workers, crash recovery, idempotency, retry/backoff, terminal failure, and dependency/contract boundary tests. Concurrency workflows use separate DI scopes, DbContexts and PostgreSQL sessions.

Not included: a real API or authentication/session implementation, complete invitation/owner lifecycle policy, other Membership role-change races, an actual external provider, continuously hosted BackgroundService lifecycle/polling, Activity, database RLS, production migrations, deployment, or performance testing. The fake publisher delivers into a PostgreSQL-backed idempotent consumer; it does not send email or contact an external broker/provider.

## Design under test

- One `ValidationDbContext` is registered scoped by `AddValidationPersistence`. The test workflow adapters are constructed with the same context instance; its `EfTransactionCoordinator` begins one transaction and commits only after the callback succeeds.
- The coordinator contract lives in Application Orchestration and exposes only a callback boundary. Orchestration has no EF Core or Persistence reference. The Persistence adapter implements that port.
- Module projects expose only small operation contracts and DTOs. EF Core mapping and repository implementations live in `Validation.Persistence`; module contracts do not expose ORM types.
- Revoke lock order is Organization row, then Membership row. Assignment locks the assignee Membership row, validates Active after acquiring that lock, then updates the Task; it does not acquire the Organization row. The shared Membership row uses parameterized PostgreSQL `SELECT … FOR UPDATE` SQL in the current transaction.
- Owner transfer serializes on Organization, then locks actor/target Membership rows in stable ID order and validates the actor's current Owner role after locking. It demotes the old Owner and promotes the active target inside one transaction; the DB filtered unique index enforces at most one active Owner.
- Invitation acceptance locks Organization, then Invitation, then any existing Membership. It checks verified email and Invitation status after locking; a same-user repeat returns the previously accepted Membership without another Outbox row.
- Invitation creation and Admin-to-Member role change both lock Organization first, then the relevant Membership row(s) in stable ID order. Invitation authorization evaluates the actor's active role only after the scoped Membership row is locked; role change follows the same lock order, so the two operations serialize.
- The requested invitation role is used for authorization (`Admin` may request only `Member`; `Owner` may request any listed role). The current Invitation entity does not persist that requested role, and acceptance still creates/reactivates a `Member` per the earlier domain decision. This discrepancy is intentional in the spike and remains an open product/domain decision; this phase does not silently change the acceptance rule.
- Open means any task state other than `Done` in this intentionally small model. Such assignments are cleared. `Done` retains its historical assignee. Owner revocation is rejected.
- Each persistence adapter calls `SaveChangesAsync` while the shared transaction remains open. A later exception rolls back all earlier saves. The integration tests read through a fresh context so they cannot pass by observing only the original change tracker.
- Failure injection is a test-only seam to force exceptions at deterministic workflow boundaries. It is not a proposed production abstraction or user-facing behavior.
- Outbox delivery is at-least-once: a short `FOR UPDATE SKIP LOCKED` claim transaction sets `Processing`, increments `AttemptCount`, and writes a per-message `ClaimToken`/`LockedUntil`. The claim commits before the publisher is called. Completion and failure updates require the matching active token, so an expired/stale worker cannot complete a message reclaimed by another worker.
- Retry uses exponential backoff (`base * 2^(attempt-1)`, capped at one hour) and a maximum-attempt terminal `Failed` state. A claim that expires after its final attempt is moved to `Failed`; it is retained with its last error/attempt count rather than deleted.
- The spike's consumer uses `EventId` as a unique idempotency key. Its processed marker and one sample logical side effect commit in the same PostgreSQL transaction. This prevents duplicate logical effects, but provider delivery remains at-least-once; exactly-once delivery is not claimed.
- `OutboxDispatcher.DispatchOnceAsync` models one worker polling iteration. It is not an actual hosted `BackgroundService`, has no production logger/metrics, and uses a fake provider and test-only crash hooks.

## Projects

```text
src/
  Validation.Domain/
  Validation.Modules.Organization/
  Validation.Modules.WorkManagement/
  Validation.Modules.Audit/
  Validation.Modules.Outbox/
  Validation.Persistence/
  Validation.Orchestration/
tests/
  Validation.Postgres.IntegrationTests/
  Validation.ArchitectureTests/
```

The spike targets `net10.0` and pins EF Core 10.0.15, Npgsql EF provider 10.0.3, xUnit 2.9.3, and Testcontainers.PostgreSql 4.17.0. These are spike dependencies, not a stack decision for the production application. Testcontainers documents the module-specific `PostgreSqlBuilder(image)` usage, and the pinned EF/Npgsql packages target the .NET 10 generation ([Testcontainers PostgreSQL module](https://dotnet.testcontainers.org/modules/postgres/), [Npgsql EF provider 10.0.3](https://www.nuget.org/packages/Npgsql.EntityFrameworkCore.PostgreSQL/10.0.3), [EF Core 10.0.15](https://www.nuget.org/packages/Microsoft.EntityFrameworkCore/10.0.15)).

## Run

Prerequisites: .NET 10 SDK, Docker Engine/Desktop running and accessible to the current user, and NuGet package restore access.

From this directory:

```powershell
dotnet restore Validation.sln
dotnet build Validation.sln --no-restore
dotnet test Validation.sln --no-build
```

The integration fixture starts `postgres:16-alpine` using Testcontainers. Docker must be available to the test process. The fixture drops and recreates the isolated `validation` database for each test; it does not connect to WorkHub or a developer database.

## Execution record

The authoring shell does not put `dotnet` on `PATH`; commands were run with `C:\Program Files\dotnet\dotnet.exe`. Docker access was enabled for the Testcontainers run. The result below is from this Phase 4 execution, not a supplied result.

## Test inventory and results

Execution environment: .NET SDK `10.0.404`, Docker Engine `29.9.3`, PostgreSQL Testcontainers image `postgres:16-alpine`. Final `dotnet build Validation.sln` succeeded with **0 warnings and 0 errors**. Final `dotnet test Validation.sln --no-build` succeeded with **36 passed, 0 failed, 0 skipped**: 32 PostgreSQL integration cases and 4 architecture cases. All Phase 1, 2A, 2B, 2C, 3, and 4 tests passed in this run.

The final suite comprises seven Phase 1 integration cases (the two theories expand to five), two Phase 2A concurrency cases, three Phase 2B cases, eight Phase 2C cases, five Phase 3 integration cases, seven Phase 4 integration cases, and four architecture cases:

| Test method | Cases | What it verifies | Acceptance mapping |
|---|---:|---|---|
| `DbContext_registration_is_scoped_to_one_instance` | 1 | Two resolutions in one DI scope return the same `ValidationDbContext`. | One scoped context can be shared within a scope. |
| `Successful_workflow_commits_all_module_changes_visible_to_independent_context` | 1 | Membership becomes Revoked; open Task assignment is cleared; Done assignment remains; one Audit and one Outbox record are committed. | Successful atomic workflow and post-commit visibility. |
| `PostgreSql_row_lock_blocks_another_transaction_until_release` | 2 | A second context/transaction waits for an Organization lock (one case) or Membership lock (one case), then proceeds after release. | PostgreSQL `FOR UPDATE` contention for the rows used by the workflow. |
| `Injected_failure_rolls_back_every_write_visible_to_independent_context` | 3 | Injected failures after Task cleanup, Membership revocation, and Audit write leave Membership Active and assignment intact, with no Audit/Outbox rows. | Atomic rollback at each requested failure point. |
| `Assignment_first_commits_then_revoke_clears_assignment_and_revokes_membership` | 1 | Assignment owns the Membership lock first; PostgreSQL reports Revoke blocked by Assignment; after Assignment commits, Revoke clears the open Task assignment and revokes Membership. | Assignment-first real workflow race and consistent final state. |
| `Revoke_first_commits_then_assignment_rechecks_membership_and_is_rejected` | 1 | Task starts assigned to the target. Revoke owns the Membership lock first; PostgreSQL reports Assignment blocked by Revoke; Revoke clears the existing assignment and commits. Assignment then reads the now-Revoked Membership and fails. | Revoke-first race, cleanup of an existing assignment, post-lock Active validation, and no new assignment to a revoked member. |
| `Concurrent_owner_transfers_serialize_and_recheck_current_owner_role` | 1 | Two Owner transfer workflows serialize on the Organization row. The second sees the old Owner is now Admin and is rejected; the final DB state has exactly one active Owner and one transfer Audit/Outbox. | Current actor authorization, ownership transfer atomicity, Owner uniqueness. |
| `Duplicate_invitation_acceptance_is_serialized_idempotent_and_emits_one_outbox_event` | 1 | Two sessions accept the same Pending Invitation for one user. The second waits, then returns idempotent success; there is one Membership and one `InvitationAccepted` Outbox record. A different user cannot take over the accepted Invitation. | Duplicate/concurrent accept, same-user idempotency, different-user rejection, no duplicate event. |
| `Invitation_with_nonmatching_verified_email_is_rejected_without_membership_or_outbox` | 1 | A verified email that differs from the pending Invitation is rejected; Invitation remains Pending and no Membership/Outbox record is created. | Invitation identity/email check and no partial writes. |
| `Invitation_first_authorizes_admin_before_owner_demotes_him` | 1 | Admin's invitation transaction locks Organization and actor Membership, checks Admin role, and pauses. Owner's role change blocks on Organization; after invitation commits, Owner changes Admin to Member. | Authorized operation commits first; common lock order serializes policy change. |
| `Role_change_first_commits_then_invitation_rechecks_membership_role_and_is_rejected` | 1 | Owner changes Admin to Member while holding Organization/Membership locks. Admin's invitation request blocks, then sees Member role and is rejected with no Invitation. | Old authorization is not reused after lock wait. |
| `Member_cannot_create_invitation` | 1 | Active Member's invitation request is rejected and no Invitation is created. | Member negative authorization. |
| `Admin_can_create_member_invitation` | 1 | Active Admin can create a Pending Invitation for requested Member role. | Admin's permitted role. |
| `Admin_cannot_invite_admin_or_owner` | 2 | Admin requests for Admin and Owner are each rejected without creating Invitations. | Admin role restrictions. |
| `Owner_is_not_limited_by_admin_invitation_role_policy` | 1 | Owner successfully creates invitations with requested Admin and Owner roles. | Owner is not subject to the Admin-only-Member restriction (requested role is not persisted; see policy note above). |
| `Membership_from_another_organization_cannot_authorize_invitation` | 1 | Admin Membership ID from Org A is supplied for an Org B request; scoped lookup finds no actor Membership and creates no Invitation. | Tenant-scoped Membership lookup; not authentication-principal binding. |
| `Composite_tenant_foreign_keys_reject_cross_tenant_inserts_and_updates` | 1 | Real PostgreSQL rejects cross-tenant Task→Project, Task→Assignee Membership, Comment→Task, Comment→Author Membership, and tenant Audit→Actor Membership INSERT and UPDATE attempts with FK violation. | Composite tenant referential integrity at the database boundary. |
| `Membership_unique_constraints_are_tenant_scoped_and_allow_only_one_active_owner` | 1 | PostgreSQL rejects duplicate same-organization membership for one User and a second active Owner, while allowing that User to join a second Organization. | Tenant-scoped uniqueness and single active Owner constraint. |
| `Tenant_queries_and_commands_do_not_expose_or_mutate_other_organization_records` | 1 | Org A actor cannot read Org B Project/Task/Comment, change/assign a Task, create a Comment, or archive a Project; mismatched actor Membership/tenant also fails closed. Independent query verifies Org B is unchanged. | Tenant-scoped query/command isolation and no cross-tenant data mutation. |
| `Revoked_membership_preserves_history_but_cannot_make_new_changes_and_is_tenant_scoped` | 1 | Revoke keeps historical Comment and Done Task assignee, clears open assignment, blocks new comment/assignment by or to revoked member, and leaves Org B Membership/Task/Comment untouched. | Revocation lifecycle, history retention, and tenant-local effects. |
| `Tenant_and_global_security_audit_records_are_separately_constrained_and_queried` | 1 | Tenant queries return only the requested Organization; global security record is separate and unscoped. PostgreSQL CHECK constraint rejects malformed tenant/global shapes. | Audit scope segregation and row-shape validation. |
| `Domain_has_no_infrastructure_or_web_framework_references` | 1 | The compiled Domain assembly does not reference EF Core, ASP.NET Core, or Npgsql. | Domain framework/persistence independence. |
| `Modules_and_orchestration_do_not_reference_persistence_or_orm` | 1 | Compiled module contract and Orchestration assemblies do not reference Persistence, EF Core, or Npgsql. | No direct module/Orchestration dependency on persistence implementation types. |
| `Tenant_work_data_contracts_require_organization_scope_and_do_not_expose_orm_entities` | 1 | Architecture test checks every `ITenantWorkStore` method starts with `organizationId` and contracts do not expose persistence entities. | Tenant scope is explicit in data-access contract; ORM entities remain private. |
| `Audit_contracts_separate_tenant_scoped_and_global_queries` | 1 | Tenant audit query requires OrganizationId and there is a separate global-security query contract. | Audit query scopes remain explicit. |
| `Outbox_and_business_audit_writes_are_invisible_to_worker_until_transaction_commit` | 1 | An independent PostgreSQL connection/worker cannot claim uncommitted Membership, Task, Audit, and Outbox changes; after commit it sees and claims the event. | Atomic business/Audit/Outbox transaction and commit visibility. |
| `Transaction_rollback_removes_business_audit_and_outbox_writes` | 1 | Injected rollback restores Membership/Task state and leaves no Audit, Outbox row, or claimable event, verified with a fresh connection. | Outbox follows business transaction rollback. |
| `Two_workers_claim_distinct_messages_in_parallel_without_holding_publish_transaction` | 1 | Two DI scopes and PostgreSQL PIDs claim different rows concurrently using `SKIP LOCKED`; a third worker claims neither active row; `pg_stat_activity` shows no open transaction while fake publishing is blocked. | Exclusive active claims, parallel distinct delivery, short DB transaction. |
| `Concurrent_duplicate_delivery_has_one_logical_consumer_effect` | 1 | Two independent PostgreSQL sessions concurrently process the same EventId; the unique processed-event key yields one marker and one side effect. | Consumer idempotency marker and effect share a transaction. |
| `Worker_crash_after_claim_is_recovered_after_lease_and_old_claim_token_is_fenced` | 1 | Test hook crashes after claim before publish; after lease expiry the event is reclaimed with a new token; old token cannot complete it. | Crash recovery, lease expiration, claim-token fencing. |
| `Crash_after_publish_before_complete_retries_delivery_but_consumer_effect_is_idempotent` | 1 | Fake provider delivers, test hook crashes before Complete, then lease recovery redelivers; provider sees two attempts but consumer retains one logical effect. | At-least-once retry after publish/complete gap, no exactly-once claim. |
| `Provider_failures_use_exponential_backoff_and_terminal_failed_state` | 1 | Fake transient provider failure schedules base then doubled backoff; after three attempts message remains observable as Failed with attempt count and last error. | Retry scheduling, bounded attempts, retained terminal failure. |

Phase 2A–2C workflow scopes have distinct PostgreSQL `ApplicationName` values and explicitly resolve different `DbContext` instances. A test-only transaction coordinator opens and retains each scoped connection, executes `SELECT pg_backend_pid()`, and records its PID. Concurrent tests assert distinct workflow PIDs. A separate observer connection queries `pg_stat_activity`, requires `wait_event_type = 'Lock'`, and checks the expected owner PID in `pg_blocking_pids(blocked_pid)` before releasing the barrier. Final-state checks use non-pooled connections where session separation is asserted. The Phase 1 success/rollback tests still use new DbContexts but do not explicitly assert distinct backend PIDs for their sequential observations.

For Owner transfer, the second workflow is proven blocked by the first on the Organization row; after release it rereads locked Membership state and rejects the now-Admin actor. For Invitation acceptance, the first transaction holds Organization and Invitation locks after creating Membership; the second is proven blocked by the first transaction (at the earlier Organization lock in the prescribed order), then observes Accepted Invitation state and returns idempotently. The test verifies the same user and differing casing of the verified email. A different user is rejected after acceptance; a mismatched email is separately rejected while the Invitation is Pending.

For Phase 2C both workflows lock Organization before Membership. In Invitation-first order, the Owner role-change waits for the Organization lock; the Admin's authorized Invitation is created before the Admin is demoted. In role-change-first order, the Invitation request waits, then re-reads the now-Member actor and is rejected. Blocking is established through the PostgreSQL PID relationship, not elapsed time. Negative cases verify Member denial, Admin role limits, Owner exception, and rejection of a Membership ID belonging to a different Organization.

The Phase 1 `PostgreSql_row_lock_blocks_another_transaction_until_release` test remains as a generic lock test and still uses a 300 ms delay after a pre-command signal; that test alone is timing-sensitive and is not the evidence for Phase 2A. The new race tests use `TaskCompletionSource` barriers to hold the owner after its Membership lock and poll PostgreSQL lock metadata with a 25-second cancellation timeout. Their 25 ms delay is only a polling cadence; the pass condition is the observed blocking PID relationship, not elapsed time. Workflow, barrier, PID wait, and final-state database calls receive the same cancellation token so a blocked test is bounded.

## What a successful spike would support

The passing results support the claim that, in this tested configuration, one scoped context can make the selected Organization/Membership, Task, Audit, and Outbox writes atomic; independent context reads observe committed/rolled-back states; and the neutral coordinator keeps EF types out of Orchestration. Phase 2A verifies Assignment/Revoke orderings; Phase 2B verifies Owner transfer and duplicate Invitation acceptance; Phase 2C verifies invitation authorization against concurrent Admin-to-Member role changes; Phase 4 verifies Outbox claiming, retry/lease recovery, and consumer idempotency against PostgreSQL. PostgreSQL blocker PIDs are observed for competing workflows. This supports the **single-DbContext spike choice for these tested workflows**, not a final production-wide persistence decision. It does not prove every module's data ownership, because one shared context can technically expose all mapped sets to its persistence assembly.

## Phase 3 evidence and boundaries

- Referential-integrity checks ran against PostgreSQL 16 via Testcontainers. For each of the five tenant relationships, both cross-tenant INSERT and UPDATE were rejected with SQLSTATE `23503` (foreign-key violation). Membership unique-index checks rejected same-tenant duplicate membership and a second active Owner with SQLSTATE `23505` (unique violation), while allowing the same User in a second Organization. Audit scope shape violations were rejected with SQLSTATE `23514` (check violation).
- Application isolation is exercised through `TenantWorkManagement` and `ITenantWorkStore`, whose read and write methods require `organizationId`; repository queries include that tenant key. Cross-tenant reads return the spike's `TenantResourceNotFoundException` policy, while cross-tenant commands fail without changing Org B rows. A Member attempting archive is denied by role; the cross-tenant archive test uses Org A Owner so it reaches the tenant-scoped lookup and returns not-found.
- The revoked-member scenario reads the resulting state through a separate context. Existing Comment author Membership remains present as a Revoked Membership, Done task keeps historical assignee, open assignment is cleared, and Org B remains unchanged. The FK proves historical records remain referentially attached because Membership is state-changed, not deleted.
- Tenant Audit reads filter by `Scope=Tenant` and `OrganizationId`; global security reads filter by `Scope=GlobalSecurity` and null OrganizationId. PostgreSQL check constraint enforces the supported row shapes. This validates the spike schema/query behavior, not a general audit-retention policy.
- Architecture tests inspect tenant-scoped `ITenantWorkStore` signatures, prevent domain entities from appearing in those contracts, and check explicit separate tenant/global Audit query methods. These checks are narrowly scoped to the spike contracts.
- RLS is not enabled or tested. Tenant isolation depends on application authorization, tenant-aware repository/query contracts, composite PK/FK constraints, and the tested negative cases. A missed tenant predicate in some future query path is not prevented by RLS in this spike.
- No Authentication implementation exists. The spike checks that a supplied Membership belongs to the supplied Organization and is Active before work; it does **not** prove that the supplied actor Membership belongs to the authenticated caller. Production must derive caller identity from a trusted authentication principal and resolve its Membership server-side. That trust binding remains unvalidated.

## Phase 4 evidence and boundaries

- Atomic visibility uses a transaction paused after Membership, Task, Audit, and Outbox writes. A separate PostgreSQL connection sees none of them and claims no event before commit; after release/commit, an independent connection sees the business changes, Audit row, and claimable Outbox row. The rollback test independently confirms all writes disappear together.
- Claiming uses PostgreSQL `FOR UPDATE SKIP LOCKED` inside a short transaction. Each claimed row gets `Processing`, incremented `AttemptCount`, a fresh per-message `ClaimToken`, and `LockedUntil`; the transaction commits before `IOutboxPublisher.PublishAsync` is invoked. Two workers run in distinct DI scopes and backend PIDs, claim distinct messages and block inside the fake publisher concurrently. A third worker finds no eligible rows. While publishing is gated, `pg_stat_activity.xact_start IS NULL` for both worker sessions.
- Consumer duplicate handling uses `EventId` as the unique primary key of the processed marker. Marker insertion uses `ON CONFLICT DO NOTHING`; the sample logical effect is inserted only when the marker was newly inserted, in the same transaction. Two independent contexts racing on one EventId produced one marker and one effect.
- Crash after claim/before publish leaves a leased Processing row. Advancing the deterministic test clock past the lease allows another claim with a fresh token; the stale token cannot complete the recovered row. Crash after fake publish/before completion demonstrates redelivery after lease expiry and two publish attempts while the consumer effect remains singular.
- Retry tests use a deterministic clock: first retry is scheduled after the base interval, second after twice the base interval, and the third failed attempt moves the retained row to `Failed`. Attempt count and last error remain queryable. The test also verifies the row is not due before `NextAttemptAt`, without using a timed sleep as race evidence.
- The status model covers `Pending`, `Processing`, `Completed`, and `Failed`; persistence includes `AttemptCount`, `NextAttemptAt`, `LockedUntil`, `ClaimToken`, and `LastError`. EventId and ClaimToken are available in the dispatcher contract as useful log identifiers; no structured logging/correlation propagation is implemented or tested. A production worker should log EventId, ClaimToken/ClaimId, attempt, result, and propagated correlation ID.
- This validates **at-least-once delivery with idempotent consumption**, not exactly-once delivery. The crash gap after provider success and before Outbox completion necessarily permits redelivery. Idempotency only covers the tested consumer database effect; external side effects must support idempotency or accept duplicates.
- The provider is a controlled fake that invokes the PostgreSQL consumer; there is no SMTP, broker, external API, or real email. The spike runs one dispatcher iteration and does not validate actual `BackgroundService` startup, polling cadence, graceful shutdown, host restart, provider timeout behavior, or production telemetry/alerting.

## Still unvalidated

- Assignment/revoke races for other interleavings, actor-membership authorization, multiple Task updates, and cancellation/failure recovery while a database lock is held.
- Membership role change versus Task assignment; Owner transfer to an Admin, owner removal/handoff policy, and other multi-transfer interleavings.
- Role-change/invitation races for Owner role changes, other target roles, simultaneous invitations, or authorization changes beyond the tested Admin-to-Member case.
- Invitation acceptance when an active or revoked Membership already exists; revoked Membership reactivation under concurrency; separate contention specifically on the Invitation row (the tested contender blocks first on Organization per lock order).
- Deadlock generation, global lock ordering across all workflows, and safe retry behavior.
- Delivery behavior against a real external provider, including its idempotency support and whether its success acknowledgment matches durable delivery.
- Poison-message review/replay tooling, alerting thresholds, retention/archival, and operator remediation for terminal Failed rows.
- Lease-expiry behavior under provider calls that exceed the lease, lease renewal/heartbeat, and duplicate external-side-effect suppression outside the tested DB consumer.
- Production host lifecycle, polling load/back-pressure behavior, parallelism limits under load, database connection pressure, and performance at production volumes.
- Isolation for data paths not represented by `ITenantWorkStore`, future modules, reporting/search/export endpoints, and any raw SQL outside the tested constraint cases.
- Authentication principal-to-User/Membership binding, authorization middleware/API behavior, and resistance to same-tenant actor ID substitution.
- PostgreSQL RLS policy design and enforcement; RLS is deliberately not used in the MVP spike.
- Explicit PostgreSQL backend-session identity for sequential fresh-context commit/rollback reads.
- Production migration ownership, query performance, and workload behavior.

## Known limitations and remaining validation

- `EnsureCreated` is used only to keep this spike minimal; migration ownership and evolution are not evaluated.
- The spike's lock adapters acquire Organization then Membership in workflow order. The contention test checks each row lock in isolation; it does not test deadlock ordering across concurrent business workflows.
- The request role for an Invitation is not stored; acceptance remains Member per the prior domain decision. Product policy must resolve whether Owner-issued Admin/Owner invitations should have an effect or whether the role choice should be removed.
- This spike receives `actorMembershipId` as a trusted workflow input and has no Authentication principal. The cross-organization test proves a foreign-tenant Membership row cannot satisfy a lookup scoped to the requested Organization; it does not prove that a caller cannot substitute another user's Membership ID from the same Organization. Production integration must derive the actor from the authenticated user and resolve that user's Membership server-side.
- Tenant negative cases cover the listed Work Management methods and five FK relationships only; they do not establish isolation for all future application queries.
- Failure injection is deliberately present in this test harness only.
- Reported restore/build success verifies the pinned spike package set in the supplied environment; it does not make these packages a production stack decision.
