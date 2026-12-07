using Microsoft.EntityFrameworkCore;
using Npgsql;
using Validation.Domain;
using Validation.Modules.Audit;
using Validation.Modules.Organization;
using Validation.Modules.WorkManagement;
using Validation.Orchestration;
using Validation.Persistence;
using Xunit;

namespace Validation.Postgres.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class TenantIsolationTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Composite_tenant_foreign_keys_reject_cross_tenant_inserts_and_updates()
    {
        var x = await SeedAsync();
        await using var db = postgres.CreateContext();
        async Task Rejected(Func<Task> action)
        {
            var error = await Assert.ThrowsAsync<PostgresException>(action);
            Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, error.SqlState);
        }

        await Rejected(() => db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO \"Tasks\" (\"OrganizationId\",\"Id\",\"ProjectId\",\"AssigneeMembershipId\",\"State\") VALUES ({x.A},{Guid.NewGuid()},{x.ProjectB},{null},'Todo')"));
        await Rejected(() => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"Tasks\" SET \"ProjectId\"={x.ProjectB} WHERE \"OrganizationId\"={x.A} AND \"Id\"={x.TaskA}"));
        await Rejected(() => db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO \"Tasks\" (\"OrganizationId\",\"Id\",\"ProjectId\",\"AssigneeMembershipId\",\"State\") VALUES ({x.A},{Guid.NewGuid()},{x.ProjectA},{x.MemberB},'Todo')"));
        await Rejected(() => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"Tasks\" SET \"AssigneeMembershipId\"={x.MemberB} WHERE \"OrganizationId\"={x.A} AND \"Id\"={x.TaskA}"));
        await Rejected(() => db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO \"Comments\" (\"OrganizationId\",\"Id\",\"TaskId\",\"AuthorMembershipId\",\"Body\",\"CreatedAt\") VALUES ({x.A},{Guid.NewGuid()},{x.TaskB},{x.MemberA},'bad',now())"));
        await Rejected(() => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"Comments\" SET \"TaskId\"={x.TaskB} WHERE \"OrganizationId\"={x.A} AND \"Id\"={x.CommentA}"));
        await Rejected(() => db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO \"Comments\" (\"OrganizationId\",\"Id\",\"TaskId\",\"AuthorMembershipId\",\"Body\",\"CreatedAt\") VALUES ({x.A},{Guid.NewGuid()},{x.TaskA},{x.MemberB},'bad',now())"));
        await Rejected(() => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"Comments\" SET \"AuthorMembershipId\"={x.MemberB} WHERE \"OrganizationId\"={x.A} AND \"Id\"={x.CommentA}"));
        await Rejected(() => db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO \"AuditRecords\" (\"Id\",\"Scope\",\"OrganizationId\",\"ActorMembershipId\",\"ActorUserId\",\"SubjectMembershipId\",\"OccurredAt\",\"Action\") VALUES ({Guid.NewGuid()},'Tenant',{x.A},{x.MemberB},{null},{x.MemberA},now(),'bad')"));
        await Rejected(() => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"AuditRecords\" SET \"ActorMembershipId\"={x.MemberB} WHERE \"Id\"={x.AuditA}"));
    }

    [Fact]
    public async Task Membership_unique_constraints_are_tenant_scoped_and_allow_only_one_active_owner()
    {
        var x = await SeedAsync();
        await using var db = postgres.CreateContext();
        var userA = await db.Memberships.Where(m => m.OrganizationId == x.A && m.Id == x.MemberA).Select(m => m.UserId).SingleAsync();
        db.Memberships.Add(new Membership(x.A, Guid.NewGuid(), userA));
        var duplicateInSameTenant = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(PostgresErrorCodes.UniqueViolation, Assert.IsType<PostgresException>(duplicateInSameTenant.InnerException).SqlState);

        await using var other = postgres.CreateContext();
        other.Memberships.Add(new Membership(x.B, Guid.NewGuid(), userA));
        await other.SaveChangesAsync(); // One global user can hold separate Memberships in multiple Organizations.

        await using var ownerContext = postgres.CreateContext();
        ownerContext.Memberships.Add(new Membership(x.A, Guid.NewGuid(), Guid.NewGuid(), "Owner"));
        var duplicateOwner = await Assert.ThrowsAsync<DbUpdateException>(() => ownerContext.SaveChangesAsync());
        Assert.Equal(PostgresErrorCodes.UniqueViolation, Assert.IsType<PostgresException>(duplicateOwner.InnerException).SqlState);
    }

    [Fact]
    public async Task Tenant_queries_and_commands_do_not_expose_or_mutate_other_organization_records()
    {
        var x = await SeedAsync();
        await using var db = postgres.CreateContext();
        var service = Service(db);
        var actorA = new TenantActorContext(x.A, x.MemberA);
        await Assert.ThrowsAsync<TenantResourceNotFoundException>(() => service.GetProjectAsync(actorA, x.ProjectB));
        await Assert.ThrowsAsync<TenantResourceNotFoundException>(() => service.GetTaskAsync(actorA, x.TaskB));
        await Assert.ThrowsAsync<TenantResourceNotFoundException>(() => service.GetCommentAsync(actorA, x.CommentB));
        await Assert.ThrowsAsync<TenantResourceNotFoundException>(() => service.ChangeTaskStateAsync(actorA, x.TaskB, TaskState.Done));
        await Assert.ThrowsAsync<TenantResourceNotFoundException>(() => service.AssignTaskAsync(actorA, x.TaskB, x.MemberA));
        await Assert.ThrowsAsync<TenantResourceNotFoundException>(() => service.CreateCommentAsync(actorA, x.TaskB, "cross tenant"));
        await Assert.ThrowsAsync<TenantResourceNotFoundException>(() => service.ArchiveProjectAsync(new TenantActorContext(x.A, x.OwnerA), x.ProjectB));
        await Assert.ThrowsAsync<TenantResourceNotFoundException>(() => service.GetTaskAsync(new TenantActorContext(x.B, x.MemberA), x.TaskB));
        await Assert.ThrowsAsync<TenantResourceNotFoundException>(() => service.GetProjectAsync(new TenantActorContext(Guid.Empty, x.MemberA), x.ProjectA));

        await using var observer = postgres.CreateContext();
        Assert.Equal(ProjectState.Active, (await observer.Projects.SingleAsync(p => p.OrganizationId == x.B && p.Id == x.ProjectB)).State);
        Assert.Equal(TaskState.Todo, (await observer.Tasks.SingleAsync(t => t.OrganizationId == x.B && t.Id == x.TaskB)).State);
        Assert.Equal(x.MemberB, (await observer.Tasks.SingleAsync(t => t.OrganizationId == x.B && t.Id == x.TaskB)).AssigneeMembershipId);
        Assert.Equal("B comment", (await observer.Comments.SingleAsync(c => c.OrganizationId == x.B && c.Id == x.CommentB)).Body);
        Assert.Equal(2, await observer.Comments.CountAsync());
    }

    [Fact]
    public async Task Revoked_membership_preserves_history_but_cannot_make_new_changes_and_is_tenant_scoped()
    {
        var x = await SeedAsync();
        await using (var db = postgres.CreateContext())
        {
            var revoke = new RevokeMembershipWorkflow(new EfTransactionCoordinator(db), new EfMembershipStore(db),
                new EfTaskAssignmentStore(db), new EfAuditWriter(db), new EfOutboxWriter(db), new NoFailureInjector(), new NoMembershipWorkflowTestBarrier());
            await revoke.ExecuteAsync(x.A, x.OwnerA, x.MemberA);
        }

        await using (var db = postgres.CreateContext())
        {
            var service = Service(db);
            var revokedActor = new TenantActorContext(x.A, x.MemberA);
            await Assert.ThrowsAsync<TenantResourceNotFoundException>(() => service.CreateCommentAsync(revokedActor, x.TaskA, "not allowed"));
            await Assert.ThrowsAsync<TenantResourceNotFoundException>(() => service.AssignTaskAsync(revokedActor, x.TaskA, x.OwnerA));
            await Assert.ThrowsAsync<TenantResourceNotFoundException>(() => service.AssignTaskAsync(new TenantActorContext(x.A, x.OwnerA), x.TaskA, x.MemberA));
        }

        await using var verify = postgres.CreateContext();
        Assert.Equal(MembershipState.Revoked, (await verify.Memberships.SingleAsync(m => m.OrganizationId == x.A && m.Id == x.MemberA)).State);
        Assert.Null((await verify.Tasks.SingleAsync(t => t.OrganizationId == x.A && t.Id == x.TaskA)).AssigneeMembershipId);
        Assert.Equal(x.MemberA, (await verify.Tasks.SingleAsync(t => t.OrganizationId == x.A && t.Id == x.DoneTaskA)).AssigneeMembershipId);
        Assert.Equal("A comment", (await verify.Comments.SingleAsync(c => c.OrganizationId == x.A && c.Id == x.CommentA)).Body);
        Assert.Equal(MembershipState.Active, (await verify.Memberships.SingleAsync(m => m.OrganizationId == x.B && m.Id == x.MemberB)).State);
        Assert.Equal(x.MemberB, (await verify.Tasks.SingleAsync(t => t.OrganizationId == x.B && t.Id == x.TaskB)).AssigneeMembershipId);
        Assert.Equal("B comment", (await verify.Comments.SingleAsync(c => c.OrganizationId == x.B && c.Id == x.CommentB)).Body);
    }

    [Fact]
    public async Task Tenant_and_global_security_audit_records_are_separately_constrained_and_queried()
    {
        var x = await SeedAsync();
        await using var db = postgres.CreateContext();
        var writer = new EfAuditWriter(db);
        await writer.WriteMembershipRevokedAsync(x.A, x.OwnerA, x.MemberA, CancellationToken.None);
        await writer.WriteMembershipRevokedAsync(x.B, x.OwnerB, x.MemberB, CancellationToken.None);
        await writer.WriteGlobalSecurityAsync(Guid.NewGuid(), "SignInRejected", CancellationToken.None);

        var reader = new EfAuditReader(db);
        var tenantA = await reader.GetTenantRecordsAsync(x.A, CancellationToken.None);
        var global = await reader.GetGlobalSecurityRecordsAsync(CancellationToken.None);
        Assert.Equal(2, tenantA.Count); // Seeded A record plus the explicitly written A record; B remains excluded.
        Assert.All(tenantA, entry => Assert.Equal(x.A, entry.OrganizationId));
        Assert.Single(global);
        Assert.Equal("GlobalSecurity", global[0].Scope);
        Assert.Null(global[0].OrganizationId);
        Assert.NotNull(global[0].ActorUserId);

        var badTenant = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(
            "INSERT INTO \"AuditRecords\" (\"Id\",\"Scope\",\"OrganizationId\",\"ActorMembershipId\",\"ActorUserId\",\"SubjectMembershipId\",\"OccurredAt\",\"Action\") VALUES (gen_random_uuid(),'Tenant',NULL,NULL,NULL,NULL,now(),'bad')"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, badTenant.SqlState);
        var badGlobal = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO \"AuditRecords\" (\"Id\",\"Scope\",\"OrganizationId\",\"ActorMembershipId\",\"ActorUserId\",\"SubjectMembershipId\",\"OccurredAt\",\"Action\") VALUES ({Guid.NewGuid()},'GlobalSecurity',{x.A},NULL,{Guid.NewGuid()},NULL,now(),'bad')"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, badGlobal.SqlState);
    }

    private static TenantWorkManagement Service(ValidationDbContext db) => new(new EfTransactionCoordinator(db), new EfMembershipStore(db), new EfTenantWorkStore(db));

    private async Task<SeedIds> SeedAsync()
    {
        await postgres.ResetAsync();
        var x = new SeedIds(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await using var db = postgres.CreateContext();
        db.Organizations.AddRange(new Organization(x.A, "A"), new Organization(x.B, "B"));
        db.Memberships.AddRange(new Membership(x.A, x.OwnerA, Guid.NewGuid(), "Owner"), new Membership(x.A, x.MemberA, Guid.NewGuid()),
            new Membership(x.B, x.OwnerB, Guid.NewGuid(), "Owner"), new Membership(x.B, x.MemberB, Guid.NewGuid()));
        db.Projects.AddRange(new WorkProject(x.A, x.ProjectA, "Project A"), new WorkProject(x.B, x.ProjectB, "Project B"));
        db.Tasks.AddRange(new WorkTask(x.A, x.ProjectA, x.TaskA, x.MemberA, TaskState.Todo), new WorkTask(x.A, x.ProjectA, x.DoneTaskA, x.MemberA, TaskState.Done), new WorkTask(x.B, x.ProjectB, x.TaskB, x.MemberB, TaskState.Todo));
        db.Comments.AddRange(new Comment(x.A, x.TaskA, x.MemberA, "A comment", DateTimeOffset.UtcNow), new Comment(x.B, x.TaskB, x.MemberB, "B comment", DateTimeOffset.UtcNow));
        db.AuditRecords.Add(new AuditRecord(x.A, x.OwnerA, x.MemberA, DateTimeOffset.UtcNow));
        await db.SaveChangesAsync();
        x.CommentA = await db.Comments.Where(c => c.OrganizationId == x.A).Select(c => c.Id).SingleAsync();
        x.CommentB = await db.Comments.Where(c => c.OrganizationId == x.B).Select(c => c.Id).SingleAsync();
        x.AuditA = await db.AuditRecords.Select(a => a.Id).SingleAsync();
        return x;
    }

    private sealed class SeedIds(Guid a, Guid b, Guid ownerA, Guid memberA, Guid ownerB, Guid memberB, Guid projectA, Guid projectB, Guid taskA, Guid taskB, Guid doneTaskA)
    {
        public Guid A { get; } = a; public Guid B { get; } = b;
        public Guid OwnerA { get; } = ownerA; public Guid MemberA { get; } = memberA;
        public Guid OwnerB { get; } = ownerB; public Guid MemberB { get; } = memberB;
        public Guid ProjectA { get; } = projectA; public Guid ProjectB { get; } = projectB;
        public Guid TaskA { get; } = taskA; public Guid TaskB { get; } = taskB; public Guid DoneTaskA { get; } = doneTaskA;
        public Guid CommentA { get; set; } public Guid CommentB { get; set; } public Guid AuditA { get; set; }
    }
}
