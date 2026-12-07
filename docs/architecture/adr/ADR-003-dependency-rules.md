# ADR-003: Dependency Rules — Tested Assembly Boundaries

## Status

**Accepted — narrow scope only.** This decision is limited to the explicit compiled-assembly and public-contract constraints below. It does not accept the full Clean/Onion dependency model or establish that the future production solution already enforces these rules.

## Context

WorkHub needs a domain model independent of frameworks and persistence, and module/application contracts must not expose persistence implementation types. Architecture Validation Phases 1–4 introduced four architecture tests. Those tests inspect a specific set of `Validation.*` spike assemblies and selected interfaces; they do not load or scan a production WorkHub solution, which does not yet exist.

## Decision

Accept only these exact constraints for the corresponding WorkHub modules when production projects are created:

1. The Domain assembly must not reference `Microsoft.EntityFrameworkCore`, `Microsoft.AspNetCore`, or `Npgsql`.
2. The tested Organization, Work Management, Audit, Outbox contract assemblies and Application Orchestration must not directly reference `Validation.Persistence`, EF Core, or Npgsql. In production, apply the equivalent rule to the real Persistence assembly and ORM packages.
3. Every `ITenantWorkStore` data-access operation must carry `organizationId` as its first parameter and must not expose the spike's persistence/domain entity types in parameters or return values.
4. Audit read contracts must keep the tenant query explicitly Organization-scoped and expose global-security reads separately.

The evidence for these constraints is the current architecture test suite. This decision does **not** accept the broader statement “all dependencies point inward” as a proven fact. Clean/Onion layering, Presentation → Application → Domain enforcement, Infrastructure port implementation direction, module-cycle prevention, and all-contract ORM isolation remain Proposed design rules until separately enforced and tested in the production solution. Vertical Slice is not a dependency rule and is not covered here.

## Alternatives

- Accept the complete Clean/Onion dependency model now. Rejected because the spike has no Presentation/API Host and its tests do not scan the full dependency graph, module cycles, or every public contract.
- Leave even the tested assembly constraints informal. Rejected because the current architecture tests provide a precise baseline and these constraints prevent direct framework/persistence coupling in the tested boundaries.
- Share ORM models between modules. Rejected because it undermines module ownership and is not needed for the tested contract boundaries.

## Consequences

- Domain framework/persistence independence and the listed module/contract boundaries are explicit constraints, not a claim that the complete production architecture has been validated.
- Production solution creation must port or adapt these tests to the actual assemblies and add checks for the real Presentation/Application/Infrastructure graph, module cycles, and every public contract before claiming full Clean/Onion enforcement.
- Current evidence does not prove module table-write ownership or prevent every future dependency from being introduced; the tests cover only named assemblies and interfaces.

## Evidence

- [BoundaryTests.cs](../../../architecture-validation/tests/Validation.ArchitectureTests/BoundaryTests.cs): `Domain_has_no_infrastructure_or_web_framework_references` checks Domain references for EF Core, ASP.NET Core, and Npgsql.
- [BoundaryTests.cs](../../../architecture-validation/tests/Validation.ArchitectureTests/BoundaryTests.cs): `Modules_and_orchestration_do_not_reference_persistence_or_orm` checks selected module contract and Orchestration assemblies for Persistence/ORM references.
- [BoundaryTests.cs](../../../architecture-validation/tests/Validation.ArchitectureTests/BoundaryTests.cs): `Tenant_work_data_contracts_require_organization_scope_and_do_not_expose_orm_entities` checks `ITenantWorkStore` signatures and entity exposure.
- [BoundaryTests.cs](../../../architecture-validation/tests/Validation.ArchitectureTests/BoundaryTests.cs): `Audit_contracts_separate_tenant_scoped_and_global_queries` checks explicit tenant/global query contracts.
- The [Evidence Matrix](../validation/evidence-matrix.md) records the verified scope and limitations. The Phase 4 suite record in [architecture-validation README](../../../architecture-validation/README.md) reports 36 passed; this reconciliation did not rerun tests.
