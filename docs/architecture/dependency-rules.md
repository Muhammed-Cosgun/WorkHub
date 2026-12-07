# Dependency Rules

## Module-internal direction

```mermaid
flowchart TD
    PRESENTATION["Presentation / REST"] --> APPLICATION["Application / feature handlers"]
    APPLICATION --> DOMAIN["Domain / aggregates and policies"]
    INFRA["Infrastructure / EF Core and adapters"] --> APPLICATION
    INFRA -. "implements ports" .-> APPLICATION
```

- Presentation depends on Application contracts and translates HTTP data. It does not implement domain policies.
- Application depends on Domain and ports/contracts. A Vertical Slice may organize handlers by use case; it does not reverse dependencies.
- Domain depends on no outer layer, framework, EF Core or transport type.
- Infrastructure implements persistence and external-system adapters. Its types do not cross module public APIs.

## Cross-module direction

```mermaid
flowchart LR
    API["API Host<br/>transport only"] --> ORCH["Application Orchestration"]
    WORKER["Background logical project<br/>same process initially"] --> OUTBOX["Outbox Application dispatch contract"]
    ORCH --> CONTRACTS["Module public Application contracts"]
    CONTRACTS --> ID["Identity & Access"]
    CONTRACTS --> ORG["Organization & Membership"]
    CONTRACTS --> WORK["Project & Work Management"]
    CONTRACTS --> COL["Collaboration"]
    CONTRACTS --> AUD["Audit"]
    ORCH --> TX["Transaction boundary"]
    ORCH --> OUTBOX
```

The diagram summarizes call direction, not that every workflow calls every module. Orchestration is HTTP-independent; modules do not reference the API Host or orchestration implementation. The API Host cannot become the business workflow hub.

## Rules

1. A module writes only its own tables through module-owned mapping/repository surfaces in the single `WorkHub.Persistence` project. There is one scoped `WorkHubDbContext`; modules do not own separate contexts in the MVP.
2. Another module's need is met by a public query/command contract, Domain/Integration Event, or an Application workflow coordinating contracts.
3. Public contracts contain stable identifiers and DTOs, not EF entities, DbContexts, repositories or Infrastructure classes.
4. No circular module references. RevokeMembership coordination belongs to Application Orchestration, not a direct Organization → Work call embedded inside Organization Infrastructure.
5. Domain Events stay within the producer's domain vocabulary. Integration Events cross the context boundary via Outbox after commit.
6. A cross-module foreign key required for tenant integrity is a database constraint, not permission to query or mutate the referenced module's tables.
7. Transaction Coordinator exposes a transaction boundary, not persistence implementation types. Persistence implements the boundary using the one scoped context. Multiple contexts sharing a transaction are not the MVP choice and have not been tested.
8. External adapters exist for actual replaceable boundaries (e-mail provider, persistence). Avoid ports for trivial internal calls with no substitution/testing boundary.

## Verification rules

Architecture checks must target production assemblies and reject module-to-module Infrastructure/ORM references, dependency cycles, DbContext leakage outside Persistence, and cross-module direct data access. They must also constrain API references to composition/registration and prohibit Background from referencing Persistence. Unit tests cover Domain rules; PostgreSQL Testcontainers tests cover composite FK tenant isolation, shared-transaction rollback, Membership assignment/revoke concurrency, Owner/invitation races, and Outbox claim/retry. Existing Validation architecture tests are not proof that the future production graph follows these rules.

