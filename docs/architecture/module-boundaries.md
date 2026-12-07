# Module Boundaries and Application Orchestration

## Module ownership

| Module / context | Owns | Public contract examples |
|---|---|---|
| Identity & Access | Global User and e-mail/password identity | Resolve authenticated User identity; account lifecycle use cases |
| Organization & Membership | Organization, Membership, Invitation and role/ownership lifecycle | Lock/validate active Membership; accept Invitation; revoke Membership; transfer Owner |
| Project & Work Management | Project and Task | Project state/Task context queries; create/update/assign/unassign Task; clear open assignments |
| Collaboration | Comment, Notification and Activity read model | Add Comment after Task/Project eligibility; create/read/mark Notification; Activity projection |
| Audit | Tenant and GlobalSecurity Audit records | Append critical Audit fact within caller's transaction |
| Outbox delivery | Outbox persistence and dispatch mechanics; not a domain context | Append Integration Event in transaction; claim/deliver committed message |

Every domain module exclusively owns writes to its tables and the mapping configuration/repository surface for those tables. The MVP has one `WorkHub.Persistence` project and one scoped `WorkHubDbContext`; there is no per-module DbContext or Infrastructure project. The central context is a persistence composition detail and is not exposed to Application, Domain, API endpoint handlers, worker code or other modules. Cross-module foreign keys are relational integrity constraints required by composite tenant relationships; they do not authorize a module to read/write another module's rows. Cross-module migrations that affect a composite relationship require coordinated review.

## Application Orchestration placement

Cross-module workflows live in an HTTP-independent Application Orchestration component. API endpoints bind REST input and call a workflow; they do not start transactions, acquire domain locks, sequence module commands, or contain business rules. BackgroundService calls application handlers and is likewise not a domain owner.

Orchestration depends only on public Application contracts and a small transaction boundary. Module contracts use identifiers and contract DTOs, never another module's entity, DbContext, repository implementation, or EF Core type. Modules do not depend on the orchestrator. This prevents circular module references while allowing a single workflow to call multiple module owners.

### RevokeMembership workflow

1. Start the shared PostgreSQL transaction.
2. Organization & Membership contract locks Organization, then the target Membership; it checks the actor's permission and checks target Membership is Active **after acquiring the Membership lock**.
3. Work Management public contract clears assignments from open tasks for that Membership. Done task assignee history remains.
4. Organization & Membership marks the same Membership row Revoked. It is not physically deleted.
5. Audit public contract writes the critical tenant audit fact in this transaction.
6. Required Integration Event records are appended to Outbox in this transaction.
7. Commit once. Any failure rolls back Membership, Task, Audit and Outbox writes together.

Archived Projects reject user Task/Comment commands. The Membership lifecycle workflow may still clear an open assignee as a required system cleanup; this does not permit user writes to an archived Project.

### Assignment/Revoke race and lock ordering

Both flows lock the same Membership row and re-check Active status after the lock has been obtained:

- Assignment locks actor and target Membership rows in stable ID order, verifies both active, then locks Project and Task and writes the assignee.
- Revoke locks Organization then target Membership, verifies it active, clears open Task assignments and marks it Revoked in the shared transaction.
- If assignment commits first, revoke waits and then clears that assignment. If revoke commits first, assignment waits, sees Revoked, and fails.

Organization row locks serialize ownership and Membership status/role changes. Assignment does not take the Organization lock, avoiding serialization of all Task writes per organization. Lock order is `Organization → Membership IDs (ascending) → Project/Task IDs (ascending)` for lifecycle workflows and `Membership IDs (ascending) → Project → Task` for assignment. Multiple Task rows are processed in stable ID order. Deviating from the order risks deadlocks.

Owner transfer locks Organization first, then source and target Membership in stable ID order. It atomically promotes the active target to Owner and demotes the previous Owner to Admin. Invitation acceptance also uses Organization-first ordering, then Invitation and Membership. The initial Owner Membership is created with its Organization in one transaction.

### Transaction Coordinator and EF Core choices

The Transaction Coordinator is a narrow Application boundary: execute a cross-module workflow in one transaction and commit/rollback it as a unit. It exposes no DbContext, EF entity or persistence implementation. The Persistence implementation uses the single scoped `WorkHubDbContext`; module adapters participate through their own contracts and share that scope. Modules retain table write ownership even though the context is centralized. A standalone single-module command uses the same persistence transaction behavior without introducing a second context.

The selected MVP topology is one scoped DbContext with module-based mapping and repository surfaces. A multiple-context alternative remains a possible future experiment, not an open MVP choice:

| Alternative | Connection/transaction | Rollback | Modularity trade-off |
|---|---|---|---|
| **A. Multiple module-scoped DbContexts (not selected)** | Contexts share one open PostgreSQL connection and transaction for cross-module workflows. | Coordinator must enlist contexts; rollback and SaveChanges lifetimes are more complex. | Stronger model separation, but the shared-transaction alternative has not been tested and adds MVP complexity. |
| **B. One scoped `WorkHubDbContext` (selected)** | One connection and transaction naturally cover all participating writes. | Coordinator controls a shared scope; failures roll back all participants. | Simpler atomicity; central context can become a coupling point. Module-owned mappings/adapters, internal visibility and architecture tests are required. |

The single-context choice is supported by Phase 1–4 selected PostgreSQL experiments for shared commit/rollback and lock behavior. Multiple contexts sharing a transaction were not tested. The coordinator contract hides the EF arrangement from Orchestration. Production migrations and complete table-write ownership still require validation.

## Domain Events and Integration Events

- A Domain Event records a business fact within its owning context.
- An Integration Event is a stable, minimal contract for another module/consumer. It is appended to Outbox in the source transaction and dispatched only after commit.
- Critical Audit records are synchronous and transactional; Activity and Notification projections are post-commit, retryable consumers.
- Outbox delivery is at-least-once. Consumers are idempotent. Retry and multi-worker claiming must prevent simultaneous processing from corrupting state or losing a message.
- `TaskAssigned`, `TaskUnassigned` and `TaskStatusChanged` remain separate facts; no broad `TaskUpdated` event is used.

## REST/API boundary

REST/OpenAPI exposes organization-scoped resource operations. State transitions such as Invitation acceptance, Membership revocation, Project archive/reactivation are explicitly described in OpenAPI. The API Host maps HTTP to Application contracts only. ASP.NET Core Identity with HttpOnly cookie is the Proposed browser MVP session approach in [ADR-008](adr/ADR-008-authentication-and-session.md); it does not change the separation between authentication and Membership-based authorization.

