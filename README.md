# WorkHub

WorkHub is a multi-tenant project and task management SaaS MVP. It brings team workspaces, projects, and task progress together in one web application.

> **MVP status:** This repository contains an MVP, not a production-ready hosted service. The local stack and automated checks are documented below. Production deployment, key management, external observability, and operational procedures remain to be completed.

## Features

- Email/password registration and sign-in with an HTTP-only cookie session.
- Organization creation and organization listing.
- Project creation and listing within an organization.
- Task creation, editing, assignment, priority and status changes.
- Tenant-aware authorization and optimistic concurrency checks for task updates.
- Local Docker Compose stack with PostgreSQL and an explicit migration job.

Invitations, membership administration, comments, notifications, custom workflows, and external integrations are not part of the current product flow.

## Screenshots

Screenshots below are captured from the running application using anonymized local demo data.

| Sign in | Dashboard |
| --- | --- |
| ![WorkHub sign-in screen](docs/screenshots/login.png) | ![WorkHub dashboard](docs/screenshots/dashboard.png) |

| Organization | Project and tasks |
| --- | --- |
| ![WorkHub organization page](docs/screenshots/organization.png) | ![WorkHub project task list](docs/screenshots/project.png) |

| Task details | Create account |
| --- | --- |
| ![WorkHub task details](docs/screenshots/task.png) | ![WorkHub registration screen](docs/screenshots/register.png) |

## Technology stack

- **Web:** React, TypeScript, Vite
- **Backend:** .NET 10, ASP.NET Core, C#
- **Persistence:** Entity Framework Core 10, PostgreSQL
- **Tests:** xUnit, ASP.NET Core functional tests, PostgreSQL Testcontainers, Vitest, Playwright
- **Local runtime:** Docker Compose

Pinned tool versions are maintained in `global.json`, `Directory.Packages.props`, and `frontend/apps/web/package.json` / `frontend/pnpm-lock.yaml`.

## Architecture overview

The backend is a modular monolith organized around bounded contexts. Domain and Application code are separated by module; a shared persistence project owns the single scoped `WorkHubDbContext`. Application orchestration coordinates cross-module workflows. The API host is the composition root and HTTP boundary. The frontend is a separate React SPA.

```mermaid
flowchart LR
  Browser[React + TypeScript SPA] -->|HTTPS / REST| API[ASP.NET Core API]
  API --> App[Module Application and Orchestration]
  App --> Domain[Module Domains]
  API --> Persistence[WorkHub.Persistence<br/>EF Core / one scoped DbContext]
  Persistence --> PG[(PostgreSQL)]
  API -. registers idle host .-> BG[WorkHub.Background]
```

The BackgroundService project is present as a hosting boundary but currently performs no Outbox processing. See [Architecture documentation](docs/architecture/README.md) and [domain model](docs/architecture/domain/README.md) for design records and validation evidence.

## Project structure

```text
src/
  WorkHub.Api/                       HTTP host and composition root
  WorkHub.Application.Abstractions/  Application-level shared contracts
  WorkHub.Application.Orchestration/ Cross-module use case coordination
  WorkHub.Persistence/               EF Core model, migrations, PostgreSQL access
  WorkHub.Background/                Background host boundary (idle in this MVP)
  Modules/Identity/                  Identity Domain and Application
  Modules/Organization/              Organization Domain and Application
  Modules/WorkManagement/            Work Management Domain and Application
  Modules/Collaboration/             Collaboration Domain and Application
  Modules/Audit/                     Audit contracts
  Modules/Outbox/                    Outbox application contracts
tests/                               Unit, integration, architecture, API functional tests
frontend/apps/web/                   React SPA and Playwright browser tests
docs/architecture/                  Architecture, ADR, domain, and validation docs
architecture-validation/            Separate experimental validation spike
```

`architecture-validation/` is an experimental spike, not part of the production application.

## Prerequisites

- Windows, macOS, or Linux with a supported shell. PowerShell 7 is needed for `scripts/e2e.ps1` on Windows.
- .NET SDK **10.0.404** (see `global.json`).
- Docker Desktop with Linux containers and Docker Compose v2 for the full stack, PostgreSQL integration tests, and E2E.
- Node.js **22** and pnpm **11.25.0** for frontend development and tests.

## Getting started

### Run the full local stack

From the repository root in PowerShell:

```powershell
Copy-Item .env.example .env
docker compose up --build -d
```

Open **https://localhost:8080**. The local web container uses a self-signed development certificate; accept/trust it only for local development. Compose binds web and PostgreSQL ports to loopback. The API and its logical BackgroundService run in the same API container.

Check service state and logs:

```powershell
docker compose ps
docker compose logs -f migrate api web
```

Stop the services while preserving local data with `docker compose down`. To delete the local database and Data Protection key volumes as well, use `docker compose down --volumes`.

### Environment configuration

The root `.env.example` contains development-only PostgreSQL database/user/password and host-port values. Copy it to `.env`; do not use these sample credentials outside a disposable local environment. `.env` is ignored by Git. The frontend's `apps/web/.env.example` contains optional Vite API proxy settings and no secrets.

The Compose defaults are intended only for local development. Do not put production secrets in `.env.example`, source code, or committed configuration.

### Optional Vite development server

To run Vite with hot reload, start PostgreSQL and apply migrations as described below, then run the API in Development with `ConnectionStrings__WorkHub` configured for the local database. From `frontend/`:

```powershell
pnpm install --frozen-lockfile
pnpm --filter @workhub/web dev
```

Vite is served at **https://localhost:5173** and proxies `/api` to `http://localhost:5133`. The proxy forwards the HTTPS scheme for Secure cookies and antiforgery checks. The local Vite certificate is self-signed.

## Database migrations

Compose uses a one-shot `migrate` service. It waits for PostgreSQL health and runs the EF Core migrator before the API starts; the API does not automatically apply migrations on startup.

To run only the database and migration job:

```powershell
docker compose up -d postgres
docker compose run --rm migrate
```

Then start the application containers with:

```powershell
docker compose up --build -d api web
```

Migration files are owned by the Persistence project and deployment migrations should be reviewed and applied as an explicit release step.

## Testing

From the repository root:

```powershell
dotnet restore WorkHub.sln
dotnet build WorkHub.sln --no-restore
dotnet test WorkHub.sln
```

PostgreSQL integration and API functional tests use Testcontainers and require Docker Desktop to be available.

Frontend checks, from `frontend/`:

```powershell
pnpm install --frozen-lockfile
pnpm --filter @workhub/web lint
pnpm --filter @workhub/web test
pnpm --filter @workhub/web build
```

The isolated real-browser E2E suite can be run from the repository root:

```powershell
./scripts/e2e.ps1
```

It uses a disposable Compose project, PostgreSQL database, and Data Protection volume, and removes that test stack afterward. The suite exercises registration/login, CSRF rejection, session recovery after reload, organization/project/task flows, stale-update feedback, logout, and protected-page access.

## API overview

The API uses REST endpoints under `/api`. Authentication uses a cookie session; mutating authenticated or registration requests use the antiforgery token flow. See [API endpoint reference](docs/api/README.md) for the currently implemented routes and request notes.

## Multi-tenancy

The current model uses a shared PostgreSQL database and schema. Organization-scoped application queries and composite database constraints protect tenant relationships. A request's user identity comes from the authenticated server-side principal; an organization identifier supplied in a route is not proof of membership. Row-Level Security is not enabled in the MVP.

## Current limitations

- This is an MVP and is **not production-ready**. No hosted deployment, production TLS ingress, or release process is configured.
- Production secrets and durable, encrypted Data Protection key storage/backup must be configured outside this repository. Local Compose persists keys in a named volume, but the key ring is not encrypted at rest. Direct Development uses ASP.NET Core's per-user default key storage outside the repository; path and OS protection vary.
- The `WorkHub.Background` hosted service currently waits for shutdown. **Outbox polling, event publishing, notifications, and background job processing are not implemented.** The presence of Outbox contracts does not mean message processing is active.
- Production observability, alerting, backup/restore objectives, and operational recovery procedures are not established.
- Invitations, membership administration, comments, notifications, and advanced workflows are not implemented in the current product flow.
- Authentication and tenant isolation have automated coverage, but production identity-provider integration and deployment-specific proxy/security configuration remain outside the MVP.

## Roadmap

The next steps are release hardening and operational readiness: select a deployment target, configure production secrets/key storage and TLS, define observability and backup/recovery objectives, and validate those choices in the target environment. Product roadmap items should be prioritized through user feedback; no future feature is promised by this document.

## Contributing

Contributions should preserve module ownership, tenant isolation, and the documented dependency rules. Before opening a change, run the backend and frontend checks above. PostgreSQL-backed tests require Docker. Architecture decisions should be discussed and documented in an ADR before changing established boundaries.

## License

No license has been selected yet. Until a license is added, no license grant should be assumed. This repository is intended to be **Private** on GitHub.

## Documentation

- [Architecture overview](docs/architecture/README.md)
- [Bounded contexts and module boundaries](docs/architecture/module-boundaries.md)
- [Technical foundation](docs/architecture/technical-foundation/solution-structure.md)
- [Domain model](docs/architecture/domain/README.md)
- [Architecture validation evidence](docs/architecture/validation/evidence-matrix.md)
- [API endpoint reference](docs/api/README.md)
