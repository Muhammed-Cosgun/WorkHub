# ADR-006: REST and OpenAPI Contract

## Status

**Proposed** — not Accepted.

## Context

React + TypeScript Web Client calls ASP.NET Core. Organization-scoped authorization and state transitions such as invitation acceptance, membership revocation and project archive need explicit API semantics.

## Decision

Propose REST endpoints documented by OpenAPI. API Host validates/translates transport data and invokes Application contracts; it does not own business orchestration. OpenAPI documents authentication requirements, organization scope, role restrictions, state transitions and error outcomes.

## Alternatives

- Undocumented ad hoc JSON endpoints make the client/server contract difficult to review and evolve.
- GraphQL adds a query model not required by current domain or MVP needs.
- Generating TypeScript client types from OpenAPI may reduce drift, but code generation and versioning policy are not selected here.

## Consequences

- HTTP contracts need compatibility and versioning rules as the product evolves.
- Error response shape, idempotency for retried commands, API versioning and TypeScript code generation remain open.
- The browser MVP session direction is Proposed as ASP.NET Core Identity plus HttpOnly Cookie in [ADR-008](ADR-008-authentication-and-session.md); implementation details and functional evidence remain open. Authentication and Membership authorization remain distinct.

## Evidence

- No REST endpoint, OpenAPI document, API Host, or generated TypeScript client exists in the validation spike. There is no direct test evidence for this ADR's HTTP contract decisions.
- [AuthorizationConcurrencyTests.cs](../../../architecture-validation/tests/Validation.Postgres.IntegrationTests/AuthorizationConcurrencyTests.cs) tests selected application invitation authorization workflows, not HTTP authorization or API responses. [TenantIsolationTests.cs](../../../architecture-validation/tests/Validation.Postgres.IntegrationTests/TenantIsolationTests.cs) tests selected application tenant contracts, not routing/middleware.
- API versioning, status/error mapping, authentication middleware, trusted tenant binding, and client/server compatibility remain unvalidated. See the [Evidence Matrix](../validation/evidence-matrix.md).

