using Validation.Domain;
using Validation.Modules.Audit;
using Validation.Modules.Organization;
using Validation.Modules.Outbox;
using Validation.Modules.WorkManagement;
using Validation.Orchestration;
using Xunit;

namespace Validation.ArchitectureTests;

public sealed class BoundaryTests
{
    [Fact]
    public void Domain_has_no_infrastructure_or_web_framework_references()
    {
        var references = typeof(Membership).Assembly.GetReferencedAssemblies().Select(x => x.Name ?? "").ToArray();
        Assert.DoesNotContain(references, x => x.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal));
        Assert.DoesNotContain(references, x => x.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal));
        Assert.DoesNotContain(references, x => x.StartsWith("Npgsql", StringComparison.Ordinal));
    }

    [Fact]
    public void Modules_and_orchestration_do_not_reference_persistence_or_orm()
    {
        var assemblies = new[]
        {
            typeof(IMembershipStore).Assembly, typeof(ITaskAssignmentStore).Assembly,
            typeof(IAuditWriter).Assembly, typeof(IOutboxWriter).Assembly,
            typeof(RevokeMembershipWorkflow).Assembly
        };
        foreach (var assembly in assemblies)
        {
            var references = assembly.GetReferencedAssemblies().Select(x => x.Name ?? "").ToArray();
            Assert.DoesNotContain("Validation.Persistence", references);
            Assert.DoesNotContain(references, x => x.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal));
            Assert.DoesNotContain(references, x => x.StartsWith("Npgsql", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Tenant_work_data_contracts_require_organization_scope_and_do_not_expose_orm_entities()
    {
        foreach (var method in typeof(ITenantWorkStore).GetMethods())
        {
            var parameters = method.GetParameters();
            Assert.NotEmpty(parameters);
            Assert.Equal("organizationId", parameters[0].Name);
            Assert.Equal(typeof(Guid), parameters[0].ParameterType);
            Assert.DoesNotContain(parameters, p => IsPersistenceEntity(p.ParameterType));
            Assert.False(IsPersistenceEntity(UnwrapTask(method.ReturnType)));
        }
    }

    [Fact]
    public void Audit_contracts_separate_tenant_scoped_and_global_queries()
    {
        var tenantQuery = typeof(IAuditReader).GetMethod(nameof(IAuditReader.GetTenantRecordsAsync))!;
        Assert.Equal(typeof(Guid), tenantQuery.GetParameters()[0].ParameterType);
        Assert.Equal("organizationId", tenantQuery.GetParameters()[0].Name);
        Assert.DoesNotContain(typeof(IAuditReader).GetMethods(), m => m.Name.Contains("All", StringComparison.OrdinalIgnoreCase));
    }

    private static Type UnwrapTask(Type type) => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Task<>)
        ? type.GetGenericArguments()[0] : type;

    private static bool IsPersistenceEntity(Type type) =>
        new[] { typeof(Organization), typeof(Membership), typeof(Invitation), typeof(WorkProject), typeof(WorkTask), typeof(Comment), typeof(AuditRecord) }
            .Contains(type);
}
