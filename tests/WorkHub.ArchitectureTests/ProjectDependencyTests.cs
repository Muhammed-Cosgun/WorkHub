using System.Xml.Linq;

namespace WorkHub.ArchitectureTests;

public sealed class ProjectDependencyTests
{
    [Fact]
    public void Domain_projects_do_not_reference_api_persistence_or_infrastructure()
    {
        var root = FindRepositoryRoot();
        var domainProjects = Directory
            .EnumerateFiles(Path.Combine(root, "src", "Modules"), "*.Domain.csproj", SearchOption.AllDirectories)
            .ToArray();

        Assert.NotEmpty(domainProjects);

        foreach (var project in domainProjects)
        {
            var references = ReadProjectReferences(project);
            var packageReferences = ReadPackageReferences(project);

            Assert.DoesNotContain(references, reference =>
                reference.Equals("WorkHub.Api", StringComparison.OrdinalIgnoreCase)
                || reference.Equals("WorkHub.Persistence", StringComparison.OrdinalIgnoreCase)
                || reference.Contains("Infrastructure", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(packageReferences, package =>
                package.Contains("EntityFrameworkCore", StringComparison.OrdinalIgnoreCase)
                || package.Contains("AspNetCore", StringComparison.OrdinalIgnoreCase)
                || package.StartsWith("Npgsql", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void Bounded_context_application_projects_reference_only_their_own_domain_project()
    {
        var root = FindRepositoryRoot();
        // Outbox is a delivery capability, not a bounded context; it intentionally has no Domain assembly.
        var applicationProjects = Directory
            .EnumerateFiles(Path.Combine(root, "src", "Modules"), "*.Application.csproj", SearchOption.AllDirectories)
            .Where(project => !Path.GetFileNameWithoutExtension(project).Equals(
                "WorkHub.Outbox.Application", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        Assert.NotEmpty(applicationProjects);

        foreach (var project in applicationProjects)
        {
            var projectName = Path.GetFileNameWithoutExtension(project);
            var expectedDomain = projectName[..^".Application".Length] + ".Domain";
            var references = ReadProjectReferences(project);
            var expected = projectName.Equals("WorkHub.WorkManagement.Application", StringComparison.OrdinalIgnoreCase)
                ? new[] { expectedDomain, "WorkHub.Organization.Application" }.Order(StringComparer.OrdinalIgnoreCase).ToArray()
                : new[] { expectedDomain };

            Assert.Equal(expected, references);
        }

        var outboxApplication = Path.Combine(
            root, "src", "Modules", "Outbox", "WorkHub.Outbox.Application", "WorkHub.Outbox.Application.csproj");
        Assert.Empty(ReadProjectReferences(outboxApplication));
    }

    [Fact]
    public void Background_references_only_outbox_application()
    {
        var root = FindRepositoryRoot();
        var project = Path.Combine(root, "src", "WorkHub.Background", "WorkHub.Background.csproj");

        Assert.Equal(new[] { "WorkHub.Outbox.Application" }, ReadProjectReferences(project));
    }

    [Fact]
    public void Identity_application_does_not_depend_on_identity_framework_or_persistence()
    {
        var root = FindRepositoryRoot();
        var project = Path.Combine(
            root, "src", "Modules", "Identity", "WorkHub.Identity.Application", "WorkHub.Identity.Application.csproj");

        Assert.Equal(new[] { "WorkHub.Identity.Domain" }, ReadProjectReferences(project));
        Assert.Empty(ReadPackageReferences(project));
    }

    [Fact]
    public void Identity_persistence_types_are_not_used_by_api_or_application_sources()
    {
        var root = FindRepositoryRoot();
        var protectedDirectories = new[]
        {
            Path.Combine(root, "src", "WorkHub.Api"),
            Path.Combine(root, "src", "Modules", "Identity", "WorkHub.Identity.Application"),
            Path.Combine(root, "src", "Modules", "Identity", "WorkHub.Identity.Domain")
        };

        foreach (var directory in protectedDirectories)
        {
            foreach (var sourceFile in Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
            {
                var source = File.ReadAllText(sourceFile);
                Assert.DoesNotContain("WorkHubIdentityUser", source, StringComparison.Ordinal);
                Assert.DoesNotContain("UserManager<", source, StringComparison.Ordinal);
                Assert.DoesNotContain("SignInManager<", source, StringComparison.Ordinal);
                Assert.DoesNotContain("WorkHubDbContext", source, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void Organization_domain_and_application_do_not_depend_on_persistence_or_web_frameworks()
    {
        var root = FindRepositoryRoot();
        var domainProject = Path.Combine(root, "src", "Modules", "Organization", "WorkHub.Organization.Domain", "WorkHub.Organization.Domain.csproj");
        var applicationProject = Path.Combine(root, "src", "Modules", "Organization", "WorkHub.Organization.Application", "WorkHub.Organization.Application.csproj");

        Assert.Empty(ReadProjectReferences(domainProject));
        Assert.Empty(ReadPackageReferences(domainProject));
        Assert.Equal(new[] { "WorkHub.Organization.Domain" }, ReadProjectReferences(applicationProject));
        Assert.Empty(ReadPackageReferences(applicationProject));

        foreach (var directory in new[] { Path.GetDirectoryName(domainProject)!, Path.GetDirectoryName(applicationProject)! })
        {
            foreach (var sourceFile in Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories)
                         .Where(path => !path.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                                        && !path.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)))
            {
                var source = File.ReadAllText(sourceFile);
                Assert.DoesNotContain("Microsoft.EntityFrameworkCore", source, StringComparison.Ordinal);
                Assert.DoesNotContain("Microsoft.AspNetCore", source, StringComparison.Ordinal);
                Assert.DoesNotContain("WorkHubDbContext", source, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void Production_project_reference_graph_is_acyclic()
    {
        var root = FindRepositoryRoot();
        var projectFiles = new[] { "src", "tests" }
            .SelectMany(directory => Directory.EnumerateFiles(
                Path.Combine(root, directory), "*.csproj", SearchOption.AllDirectories))
            .ToArray();

        var projectPaths = projectFiles.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var graph = projectFiles.ToDictionary(
            project => project,
            project => ReadProjectReferencePaths(project).ToArray(),
            StringComparer.OrdinalIgnoreCase);

        var unknownReferences = graph
            .SelectMany(entry => entry.Value.Where(reference => !projectPaths.Contains(reference)))
            .ToArray();
        Assert.Empty(unknownReferences);

        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var path = new List<string>();
        var cycles = new List<string>();

        bool Visit(string project)
        {
            if (active.Contains(project))
            {
                var cycleStart = path.FindIndex(item => item.Equals(project, StringComparison.OrdinalIgnoreCase));
                cycles.Add(string.Join(" -> ", path.Skip(cycleStart).Append(project)));
                return true;
            }

            if (!visited.Add(project))
            {
                return false;
            }

            active.Add(project);
            path.Add(project);

            foreach (var dependency in graph[project])
            {
                Visit(dependency);
            }

            path.RemoveAt(path.Count - 1);
            active.Remove(project);
            return false;
        }

        foreach (var project in projectFiles)
        {
            Visit(project);
        }

        Assert.True(cycles.Count == 0, $"Circular ProjectReference(s) found: {string.Join("; ", cycles)}");
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "WorkHub.sln")))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException("Could not locate the WorkHub solution root.");
    }

    private static string[] ReadProjectReferences(string projectPath) =>
        ReadProjectReferencePaths(projectPath)
            .Select(path => Path.GetFileNameWithoutExtension(path))
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private static string[] ReadPackageReferences(string projectPath)
    {
        var document = XDocument.Load(projectPath);
        return document
            .Descendants()
            .Where(element => element.Name.LocalName == "PackageReference")
            .Select(element => (string?)element.Attribute("Include"))
            .Where(include => !string.IsNullOrWhiteSpace(include))
            .Select(include => include!)
            .ToArray();
    }

    private static IEnumerable<string> ReadProjectReferencePaths(string projectPath)
    {
        var document = XDocument.Load(projectPath);
        var references = document
            .Descendants()
            .Where(element => element.Name.LocalName == "ProjectReference")
            .Select(element => (string?)element.Attribute("Include"))
            .Where(include => !string.IsNullOrWhiteSpace(include));

        return references.Select(include => Path.GetFullPath(Path.Combine(
            Path.GetDirectoryName(projectPath)!,
            include!.Replace('\\', Path.DirectorySeparatorChar))));
    }
}
