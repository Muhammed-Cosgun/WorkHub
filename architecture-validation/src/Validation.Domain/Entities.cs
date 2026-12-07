namespace Validation.Domain;

public enum MembershipState { Active, Revoked }
public enum TaskState { Todo, InProgress, Done }
public enum InvitationState { Pending, Accepted }
public enum ProjectState { Active, Archived }
public enum AuditScope { Tenant, GlobalSecurity }

public sealed class Organization
{
    private Organization() { }
    public Organization(Guid id, string name) { Id = id; Name = name; }
    public Guid Id { get; private set; }
    public string Name { get; private set; } = "";
}

public sealed class Membership
{
    private Membership() { }
    public Membership(Guid organizationId, Guid id, Guid userId, string role = "Member")
    { OrganizationId = organizationId; Id = id; UserId = userId; Role = role; State = MembershipState.Active; }
    public Guid OrganizationId { get; private set; }
    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public string Role { get; private set; } = "Member";
    public MembershipState State { get; private set; }
    public void Revoke()
    {
        if (State != MembershipState.Active) throw new InvalidOperationException("Membership must be active before revocation.");
        if (Role == "Owner") throw new InvalidOperationException("Owner must transfer ownership before leaving.");
        State = MembershipState.Revoked;
    }
    public void PromoteToOwner()
    {
        if (State != MembershipState.Active) throw new InvalidOperationException("Only an active member can become Owner.");
        Role = "Owner";
    }
    public void DemoteOwnerToAdmin()
    {
        if (State != MembershipState.Active || Role != "Owner") throw new InvalidOperationException("Only the active Owner can transfer ownership.");
        Role = "Admin";
    }
    public void ReactivateAsMember()
    {
        if (State != MembershipState.Revoked) throw new InvalidOperationException("Only a revoked Membership can be reactivated.");
        Role = "Member";
        State = MembershipState.Active;
    }
    public void DemoteAdminToMember()
    {
        if (State != MembershipState.Active || Role != "Admin") throw new InvalidOperationException("Only an active Admin can be changed to Member.");
        Role = "Member";
    }
}

public sealed class Invitation
{
    private Invitation() { }
    public Invitation(Guid organizationId, Guid id, string invitedEmail)
    {
        OrganizationId = organizationId; Id = id;
        InvitedEmail = NormalizeEmail(invitedEmail);
        State = InvitationState.Pending;
    }
    public Guid OrganizationId { get; private set; }
    public Guid Id { get; private set; }
    public string InvitedEmail { get; private set; } = "";
    public InvitationState State { get; private set; }
    public Guid? AcceptedByUserId { get; private set; }
    public Guid? AcceptedMembershipId { get; private set; }
    public bool MatchesVerifiedEmail(string email) =>
        string.Equals(InvitedEmail, NormalizeEmail(email), StringComparison.Ordinal);
    public bool WasAcceptedBy(Guid userId) => State == InvitationState.Accepted && AcceptedByUserId == userId;
    public void Accept(Guid userId, Guid membershipId)
    {
        if (State != InvitationState.Pending) throw new InvalidOperationException("Invitation is not pending.");
        State = InvitationState.Accepted;
        AcceptedByUserId = userId;
        AcceptedMembershipId = membershipId;
    }
    private static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();
}

public sealed class WorkProject
{
    private WorkProject() { }
    public WorkProject(Guid organizationId, Guid id, string name) { OrganizationId = organizationId; Id = id; Name = name; State = ProjectState.Active; }
    public Guid OrganizationId { get; private set; }
    public Guid Id { get; private set; }
    public string Name { get; private set; } = "";
    public ProjectState State { get; private set; }
    public void Archive() => State = ProjectState.Archived;
}

public sealed class WorkTask
{
    private WorkTask() { }
    public WorkTask(Guid organizationId, Guid projectId, Guid id, Guid? assigneeMembershipId, TaskState state)
    { OrganizationId = organizationId; ProjectId = projectId; Id = id; AssigneeMembershipId = assigneeMembershipId; State = state; }
    public Guid OrganizationId { get; private set; }
    public Guid ProjectId { get; private set; }
    public Guid Id { get; private set; }
    public Guid? AssigneeMembershipId { get; private set; }
    public TaskState State { get; private set; }
    public void ClearAssignee() => AssigneeMembershipId = null;
    public void AssignTo(Guid membershipId)
    {
        if (State == TaskState.Done) throw new InvalidOperationException("Done tasks cannot be assigned in this spike.");
        AssigneeMembershipId = membershipId;
    }
    public void ChangeState(TaskState state) => State = state;
}

public sealed class Comment
{
    private Comment() { }
    public Comment(Guid organizationId, Guid taskId, Guid authorMembershipId, string body, DateTimeOffset createdAt)
    {
        if (string.IsNullOrWhiteSpace(body)) throw new ArgumentException("Comment body is required.", nameof(body));
        OrganizationId = organizationId; Id = Guid.NewGuid(); TaskId = taskId;
        AuthorMembershipId = authorMembershipId; Body = body.Trim(); CreatedAt = createdAt;
    }
    public Guid OrganizationId { get; private set; }
    public Guid Id { get; private set; }
    public Guid TaskId { get; private set; }
    public Guid AuthorMembershipId { get; private set; }
    public string Body { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; }
}

public sealed class AuditRecord
{
    private AuditRecord() { }
    public AuditRecord(Guid organizationId, Guid actorMembershipId, Guid subjectMembershipId, DateTimeOffset occurredAt, string action = "MembershipRevoked")
    { Id = Guid.NewGuid(); Scope = AuditScope.Tenant; OrganizationId = organizationId; ActorMembershipId = actorMembershipId; SubjectMembershipId = subjectMembershipId; OccurredAt = occurredAt; Action = action; }
    public static AuditRecord GlobalSecurity(Guid actorUserId, DateTimeOffset occurredAt, string action)
    {
        return new AuditRecord
        {
            Id = Guid.NewGuid(), Scope = AuditScope.GlobalSecurity, ActorUserId = actorUserId,
            OccurredAt = occurredAt, Action = action
        };
    }
    public Guid Id { get; private set; }
    public AuditScope Scope { get; private set; }
    public Guid? OrganizationId { get; private set; }
    public Guid? ActorMembershipId { get; private set; }
    public Guid? ActorUserId { get; private set; }
    public Guid? SubjectMembershipId { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; }
    public string Action { get; private set; } = "";
}

public sealed class OutboxMessage
{
    private OutboxMessage() { }
    public OutboxMessage(Guid organizationId, Guid membershipId, DateTimeOffset occurredAt, string eventType = "MembershipRevoked")
    { Id = Guid.NewGuid(); OrganizationId = organizationId; MembershipId = membershipId; OccurredAt = occurredAt; EventType = eventType; Status = OutboxStatus.Pending; NextAttemptAt = occurredAt; }
    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Guid MembershipId { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; }
    public string EventType { get; private set; } = "";
    public OutboxStatus Status { get; private set; }
    public int AttemptCount { get; private set; }
    public DateTimeOffset NextAttemptAt { get; private set; }
    public DateTimeOffset? LockedUntil { get; private set; }
    public Guid? ClaimToken { get; private set; }
    public string? LastError { get; private set; }
}

public enum OutboxStatus { Pending, Processing, Completed, Failed }

