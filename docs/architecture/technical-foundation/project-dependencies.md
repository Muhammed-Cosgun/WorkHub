# Technical Foundation: Project Dependencies

## ProjectReference graph

Arrow direction means “depends on”. The graph is the intended production solution graph, not a graph already enforced by the spike.

```mermaid
flowchart LR
  API["WorkHub.Api"] --> ORCH["WorkHub.Application.Orchestration"]
  API --> PERSIST["WorkHub.Persistence<br/>composition registration only"]
  API --> BG["WorkHub.Background"]
  API --> IDA["Identity.Application"]
  API --> ORGA["Organization.Application"]
  API --> WMA["WorkManagement.Application"]
  API --> COLA["Collaboration.Application"]

  ORCH --> TX["Application.Abstractions"]
  ORCH --> IDA
  ORCH --> ORGA
  ORCH --> WMA
  ORCH --> COLA
  ORCH --> AUD["Audit.Contracts"]
  ORCH --> OUT["Outbox.Application"]

  IDA --> IDD["Identity.Domain"]
  ORGA --> ORGD["Organization.Domain"]
  WMA --> WMD["WorkManagement.Domain"]
  COLA --> COLD["Collaboration.Domain"]

  PERSIST --> TX
  PERSIST --> IDA
  PERSIST --> ORGA
  PERSIST --> WMA
  PERSIST --> COLA
  PERSIST --> AUD
  PERSIST --> OUT
  PERSIST --> IDD
  PERSIST --> ORGD
  PERSIST --> WMD
  PERSIST --> COLD

  BG --> OUT
```

`WorkHub.Api` may reference `WorkHub.Persistence` to invoke its DI registration at the composition root. Endpoint handlers must not receive `WorkHubDbContext` or persistence repositories. `WorkHub.Background` depends only on the Outbox Application dispatch contract; it must not reference Persistence or EF Core. The API composition root supplies the concrete store registration through host DI without making the worker know its implementation.

## Enforced dependency rules

1. A bounded context Application references only its own Domain. It may expose stable IDs and DTOs, never domain entities, EF models or repositories from another module.
2. Domain assemblies reference no EF Core, ASP.NET Core, Npgsql or other bounded-context assemblies.
3. Cross-module workflows call only public Application contracts from `WorkHub.Application.Orchestration`. No module calls another module's Infrastructure, DbContext or internal Domain model.
4. Cross-module business workflows that require atomic coordination must enter through Orchestration. A workflow must not be reconstructed in an API endpoint, BackgroundService, or one module's persistence adapter.
5. `WorkHub.Persistence` is the only project with EF Core/Npgsql and the only project that knows `WorkHubDbContext`. Application and Domain code cannot reference it.
6. The shared transaction port exposes begin/execute/commit semantics without exposing EF Core types. Persistence implements it using the one scoped context. Orchestration owns workflow sequencing; Persistence owns transaction mechanics.
7. API references Persistence only from DI/composition code. Architecture tests should constrain the reference's actual use, not merely permit arbitrary endpoint access.
8. Background knows the Outbox dispatch contract and external publisher port, not Persistence implementation classes. Persistence registers the Outbox store implementation at composition time.
9. Module table ownership is enforced by module-specific repository/adapter surfaces and production architecture tests. A composite FK does not grant cross-module read/write permission.
10. ProjectReference cycles are forbidden. Domain Events remain within a producer context; stable Integration Event contracts cross through Outbox after commit.

## Authentication boundary

ASP.NET Core Identity types remain inside Identity Application/Persistence adapters. The validated authentication principal contains the global WorkHub `UserId` claim. API middleware/endpoint boundary resolves that claim into the current-user abstraction; for organization operations, the server loads the matching active Membership for the requested organization and applies role authorization. Cookie claims must not be treated as the current Membership/role authority because roles can change or membership can be revoked after cookie issuance.

## Background logical host

`WorkHub.Background` is a separate logical worker project/component, initially registered and executed in the API process. The project separation enables a later process entry point without coupling worker code to the API endpoint layer. It does not imply that a second OS process or independently managed `IHost` exists in MVP. A separate deployment is a future operational decision.

