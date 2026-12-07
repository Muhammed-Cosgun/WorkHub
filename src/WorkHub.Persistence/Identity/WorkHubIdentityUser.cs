using Microsoft.AspNetCore.Identity;

namespace WorkHub.Persistence.Identity;

public sealed class WorkHubIdentityUser : IdentityUser<Guid>
{
    public required string DisplayName { get; set; }
}
