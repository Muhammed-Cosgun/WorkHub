# ADR-007: Technology Stack

## Status

**Proposed** — not Accepted.

## Context

The approved architecture direction names React + TypeScript, ASP.NET Core, REST/OpenAPI, EF Core and PostgreSQL. Team capability and deployment platform remain unknown. The Architecture Validation spike has exercised a selected .NET/EF Core/PostgreSQL subset, but it is not a production API or deployment prototype.

## Decision

Propose React + TypeScript for the Web Client; ASP.NET Core for API Host and a separate logical Background project running in the same process initially; REST/OpenAPI for the contract; EF Core with one scoped `WorkHubDbContext` in `WorkHub.Persistence`; PostgreSQL for shared database/schema. Browser authentication is proposed as ASP.NET Core Identity plus HttpOnly Cookie in [ADR-008](ADR-008-authentication-and-session.md). No external Identity Provider is included. E-mail provider remains an external integration choice, not a fixed vendor.

## Alternatives

- A server-rendered client could reduce separate client/API concerns, but is outside the approved React SPA direction.
- A different backend or database could be evaluated if team expertise or hosting constraints require it; no evidence currently justifies changing the approved stack direction.
- Multiple module-scoped DbContexts sharing a transaction were considered but are not selected for MVP; they have not been prototyped. See ADR-004 for the selected single-context approach and its limits.

## Consequences

- The stack aligns with the approved SPA + modular backend direction and supports a shared PostgreSQL transaction model.
- The pinned .NET/EF Core/Npgsql/PostgreSQL subset has passed the spike build and selected PostgreSQL integration tests. This validates only those versions and use cases; the multiple-DbContext option, migrations, and complete module data ownership remain untested.
- Authentication implementation and cookie-origin/CSRF details, hosting, observability and email provider remain open implementation decisions; the recommended browser session is documented in Proposed ADR-008.

## Evidence

- The current [architecture-validation README](../../../architecture-validation/README.md) records .NET SDK 10.0.404, EF Core 10.0.15, Npgsql EF provider 10.0.3, and PostgreSQL 16 (`postgres:16-alpine`), with 36 passed, 0 failed, 0 skipped and build 0 warnings/0 errors. This reconciliation did not rerun the suite.
- [PostgresFixture.cs](../../../architecture-validation/tests/Validation.Postgres.IntegrationTests/PostgresFixture.cs) starts PostgreSQL through Testcontainers. [RevokeMembershipTests.cs](../../../architecture-validation/tests/Validation.Postgres.IntegrationTests/RevokeMembershipTests.cs) and [OutboxReliabilityTests.cs](../../../architecture-validation/tests/Validation.Postgres.IntegrationTests/OutboxReliabilityTests.cs) exercise selected EF/PostgreSQL transaction and Outbox behavior.
- There is no React/TypeScript project, ASP.NET Core API Host, auth implementation, production deployment, or production performance/operability test. See the [Evidence Matrix](../validation/evidence-matrix.md).

