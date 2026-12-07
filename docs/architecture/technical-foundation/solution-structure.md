# Technical Foundation: Solution Structure

## Status and scope

This blueprint records the selected MVP technical direction for the production solution. It does not mean that production code exists or that the architecture has been validated beyond the scenarios listed in [the Evidence Matrix](../validation/evidence-matrix.md). ADR-003 remains Accepted only for its existing narrow, test-backed constraints. ADR-001, ADR-002, ADR-004–008 remain Proposed.

## Selected solution layout

```text
WorkHub.sln
Directory.Build.props
Directory.Packages.props
global.json
.editorconfig
.gitignore
.env.example
docker-compose.yml

src/
  WorkHub.Api/
    Endpoints/ Middleware/ Authentication/ OpenApi/ Composition/
  WorkHub.Application.Abstractions/
    Transactions/
  WorkHub.Application.Orchestration/
    Identity/ Organizations/ Memberships/ Projects/ Tasks/
  WorkHub.Background/
    Outbox/
  WorkHub.Persistence/
    DbContext/ Identity/ Organization/ WorkManagement/
    Collaboration/ Audit/ Outbox/ Migrations/ DependencyInjection/
  Modules/
    Identity/
      WorkHub.Identity.Domain/
      WorkHub.Identity.Application/
    Organization/
      WorkHub.Organization.Domain/
      WorkHub.Organization.Application/
    WorkManagement/
      WorkHub.WorkManagement.Domain/
      WorkHub.WorkManagement.Application/
    Collaboration/
      WorkHub.Collaboration.Domain/
      WorkHub.Collaboration.Application/
    Audit/
      WorkHub.Audit.Contracts/
    Outbox/
      WorkHub.Outbox.Application/

frontend/apps/web/src/
  app/ routes/ features/ entities/ shared/ api/ styles/

tests/
  WorkHub.Identity.UnitTests/
  WorkHub.Organization.UnitTests/
  WorkHub.WorkManagement.UnitTests/
  WorkHub.IntegrationTests/
  WorkHub.ArchitectureTests/
  WorkHub.Api.FunctionalTests/
```

Identity, Organization, WorkManagement and Collaboration receive separate Domain and Application assemblies because their domain behavior and use cases justify a compile-time seam. Audit is initially an append-only record contract, while Outbox is a delivery capability; separate Domain assemblies are not justified by the current model. Vertical Slices are feature folders inside Application projects, not projects of their own.

There are no per-module Infrastructure projects in this MVP. A single `WorkHub.Persistence` owns the EF Core model and adapters, with mappings organized by owning context. This aligns one DbContext with one connection and transaction while keeping application/domain assemblies independent of EF Core. The cost is that a central persistence assembly can technically reach all mappings; architecture tests and module-owned adapter surfaces must enforce write ownership.

## Project responsibilities

| Project | Responsibility | Allowed dependencies | Forbidden dependencies |
|---|---|---|---|
| `WorkHub.Api` | Composition root, REST endpoints, HTTP validation/translation, middleware and OpenAPI | Application contracts/orchestration; Persistence and Background only from composition/registration code | Domain rules, direct DbContext/repository use in endpoints, cross-module workflow implementation |
| `WorkHub.Application.Abstractions` | Narrow transaction boundary contract | Base framework contracts only | EF Core, Npgsql, domain entities, transport types |
| `WorkHub.Application.Orchestration` | HTTP-independent workflows spanning modules and one transaction | Module public Application contracts; transaction boundary | API, Persistence, EF Core, module Domain entities |
| `WorkHub.Background` | Logical worker runtime and hosted-service adapter | Outbox Application public dispatch contract | Persistence implementation, DbContext/EF model, business domain entities |
| `WorkHub.Persistence` | One `WorkHubDbContext`, module mappings/adapters, migrations, transaction implementation, Outbox store | Module Application ports/contracts and Domain assemblies for mapping | Owning business rules, module-to-module domain calls, public DbContext exposure |
| `*.Domain` | Context-owned entities, aggregates, value objects and invariants | No framework/persistence/transport dependencies | Other bounded context Domain/Application, EF Core, ASP.NET Core, Npgsql |
| `*.Application` | Feature use cases, input/output contracts and module public contracts | Its own Domain; narrowly needed ports | Other module Domain/Infrastructure, Persistence/EF types, API Host |
| `WorkHub.Audit.Contracts` | Tenant and global Audit append/read contract | Stable identifiers and DTOs | ORM models, Persistence references |
| `WorkHub.Outbox.Application` | Claim/dispatch/completion contract and publisher port | Stable integration-event contract | EF Core, DbContext, Persistence implementation |

The `Application.Abstractions` project is intentionally narrow: it exists for the proven shared-transaction boundary, not as a general `Common` library. Additions require a concrete cross-cutting use case and ownership review.

## Authentication and first slices

The first delivery sequence is:

1. **Identity:** Register, Login, Logout and Current User. Authentication uses ASP.NET Core Identity behind Identity Application/Persistence adapters; ASP.NET Identity types stay out of WorkHub Domain and public module contracts.
2. **Organization:** Create Organization and initial Owner Membership. The authenticated global `UserId` is resolved from the validated principal; Organization and Owner Membership are persisted in one transaction. Critical Audit and Outbox writes, if required by the use case, join that transaction.

The Organization aggregate and Membership aggregate remain distinct roots. The creation use case coordinates them; it does not embed Membership as an Organization entity collection.

The API, Application, Domain and Persistence participants for these slices are:

```mermaid
sequenceDiagram
    actor U as Browser user
    participant API as WorkHub.Api
    participant APP as Identity / Organization Application
    participant DOM as Context Domain
    participant P as WorkHub.Persistence adapter
    participant DB as PostgreSQL / WorkHubDbContext

    alt Register
        U->>API: POST register
        API->>APP: Register(input)
        APP->>DOM: Create global WorkHub User
        APP->>P: Create credential and persist User mapping
        P->>DB: Identity account + WorkHub User mapping
        DB-->>P: Persisted UserId
        P-->>APP: Registration result
        APP-->>API: Result
        API-->>U: Created response
    else Login
        U->>API: POST login
        API->>APP: Authenticate(credentials)
        APP->>P: Verify credentials and resolve UserId
        P->>DB: ASP.NET Identity credential lookup
        DB-->>P: Verified principal identity
        P-->>APP: Global WorkHub UserId
        APP-->>API: Authentication result
        API-->>U: Set HttpOnly session cookie
    end

    U->>API: POST organizations (authenticated cookie)
    API->>APP: CreateOrganization(trusted UserId, input)
    APP->>DOM: Create Organization and Owner Membership
    APP->>P: Persist both roots in shared transaction
    P->>DB: Begin, write Organization + Membership, Audit/Outbox, commit
    DB-->>P: Commit result
    P-->>APP: Created IDs
    APP-->>API: Result
    API-->>U: 201 Created
```

Login verifies credentials through the Identity Application and persistence adapter; the API authentication boundary issues the cookie. Logout calls the sign-out/session adapter and expires the cookie. Current User uses the validated principal's global UserId and an Identity Application query to return the WorkHub account projection; it does not resolve organization roles. Organization creation applies Domain policies and persists Organization and Membership through the shared transaction. This flow proposes storing WorkHub User identity and credential mapping atomically through the shared persistence boundary; exact division of password credential operations versus WorkHub User lifecycle policy must be implemented without making ASP.NET Identity the Domain model.

## Persistence and migrations

`WorkHub.Persistence` contains the single scoped `WorkHubDbContext`. Each context has its own mapping group (for example `Organization/` and `WorkManagement/`) and repository adapter surface. A module writes only its own tables through its own adapter; other contexts are queried or commanded through public Application contracts. Composite tenant constraints are database integrity rules, not permission to access another module's data.

There is one migration set for the shared PostgreSQL schema, maintained by Persistence and reviewed with all affected module owners. Cross-module composite FK changes require coordinated review. Production migration generation must use the production startup configuration and the selected migrations assembly; CI should verify that migrations build and the schema can be applied to an empty PostgreSQL database. Deployment must use an explicit migration step, account for rolling-version compatibility, avoid destructive changes without a staged data migration, and not let every API replica race to migrate at startup. The spike's `EnsureCreated` does not validate this strategy.

## Test and CI organization

- Domain unit tests cover invariants without a database.
- Application tests cover use-case outcomes and orchestration contract behavior.
- PostgreSQL Testcontainers integration tests cover actual constraints, transactions, locks, migrations and Outbox behavior.
- Architecture tests inspect the real production assemblies: forbidden ProjectReferences, Domain framework independence, module cycles, contracts free of ORM types, API endpoint limits, worker-to-persistence isolation and module-owned write adapters.
- API functional tests exercise ASP.NET Core Identity registration/login/logout/current-user behavior, cookie flags, antiforgery and authorization over HTTP. These are not covered by the current spike.
- Frontend CI runs type-check, lint, unit tests and build; exact runner/tooling remains a repository implementation choice.

The Phase 1–4 spike evidence is reusable as scenario guidance, not a substitute for tests against `WorkHub.*` production assemblies.

## Repository-level files

`global.json` pins the supported SDK feature band; `Directory.Build.props` centralizes shared compiler/nullability/analyzer policy; `Directory.Packages.props` centralizes NuGet package versions; `.editorconfig` defines formatting; `.env.example` documents local variable names without secrets; `.gitignore` excludes build and local artifacts; Compose defines local PostgreSQL only. Frontend lockfiles pin JavaScript dependencies. CI workflow files orchestrate checks; they do not define application architecture.

## Risks and open implementation questions

- The central DbContext provides a convenient path to every mapping; production architecture tests must prove real assembly and write-surface rules.
- Module-specific table naming/schema ownership and migration review workflow need team agreement.
- ASP.NET Identity schema and WorkHub User representation must be mapped without leaking `IdentityUser` into Domain.
- Cookie/CORS/CSRF behavior depends on SPA/API origin topology; deployment origins are not selected.
- BackgroundService will be a separate logical worker component/project but initially shares the API process/resources. The production host lifecycle, shutdown, poll cadence and later process split criteria remain open.
- Production query coverage, performance targets, RLS and data retention remain unvalidated.

