using WorkHub.Background;
using WorkHub.Persistence;
using WorkHub.Api.Composition;
using Microsoft.AspNetCore.DataProtection;

var builder = WebApplication.CreateBuilder(args);

var dataProtectionKeyPath = builder.Configuration["DataProtection:KeyPath"];
if (builder.Environment.IsProduction() && string.IsNullOrWhiteSpace(dataProtectionKeyPath))
{
    throw new InvalidOperationException("Production requires a persistent DataProtection:KeyPath for authentication cookies.");
}
if (!string.IsNullOrWhiteSpace(dataProtectionKeyPath))
{
    builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(dataProtectionKeyPath));
}

// Composition root only: Identity endpoints are registered here; module business rules stay in their applications.
builder.Services.AddWorkHubApi(builder.Configuration);
builder.Services.AddWorkHubPersistence(builder.Configuration, builder.Environment.IsDevelopment());
builder.Services.AddWorkHubBackground();

var app = builder.Build();

app.UseForwardedHeaders();
app.UseWorkHubApiMiddleware();
app.MapWorkHubHealthChecks();
app.MapIdentityEndpoints();
app.MapOrganizationEndpoints();
app.MapWorkManagementEndpoints();

await app.RunAsync();

public partial class Program { }
