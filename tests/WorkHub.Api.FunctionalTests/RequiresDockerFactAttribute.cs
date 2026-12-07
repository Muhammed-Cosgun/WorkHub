using System.Diagnostics;
using Xunit;

namespace WorkHub.Api.FunctionalTests;

public sealed class RequiresDockerFactAttribute : FactAttribute
{
    private static readonly string? UnavailableReason = DockerAvailability.GetUnavailableReason();

    public RequiresDockerFactAttribute()
    {
        if (UnavailableReason is not null)
        {
            Skip = UnavailableReason;
        }
    }
}

internal static class DockerAvailability
{
    public static string? GetUnavailableReason()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("docker", "info --format {{.ServerVersion}}")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            });
            if (process is null)
            {
                return "PostgreSQL integration test skipped: Docker CLI is unavailable.";
            }

            if (!process.WaitForExit(3000))
            {
                process.Kill(entireProcessTree: true);
                return "PostgreSQL integration test skipped: Docker daemon did not respond within 3 seconds.";
            }

            return process.ExitCode == 0
                ? null
                : "PostgreSQL integration test skipped: Docker daemon is unavailable.";
        }
        catch (Exception)
        {
            return "PostgreSQL integration test skipped: Docker CLI or daemon is unavailable.";
        }
    }
}
