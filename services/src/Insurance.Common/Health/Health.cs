using Insurance.Common.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace Insurance.Common.Health;

/// <summary>Ready when the schema migrations are applied and the database answers.</summary>
public sealed class DatabaseHealthCheck(SchemaMigrator migrator, NpgsqlDataSource dataSource) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        if (!migrator.Completed)
        {
            return HealthCheckResult.Unhealthy("schema migrations not applied yet");
        }

        try
        {
            await using var command = dataSource.CreateCommand("SELECT 1");
            return (int)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))! == 1
                ? HealthCheckResult.Healthy("database reachable")
                : HealthCheckResult.Unhealthy("unexpected database answer");
        }
        catch (NpgsqlException e)
        {
            return HealthCheckResult.Unhealthy("database unreachable", e);
        }
    }
}

/// <summary>
/// Container health check without curl: `dotnet Service.dll --health-check` calls the readiness endpoint and returns
/// exit code 0 or 1.
/// </summary>
public static class HealthProbe
{
    public static bool Requested(string[] args) => args.Contains("--health-check");

    public static async Task<int> RunAsync()
    {
        var port = Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS")?.Split(';')[0] ?? "8080";
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        try
        {
            using var response = await client.GetAsync(new Uri($"http://localhost:{port}/health/ready")).ConfigureAwait(false);
            return response.IsSuccessStatusCode ? 0 : 1;
        }
        catch (HttpRequestException)
        {
            return 1;
        }
        catch (TaskCanceledException)
        {
            return 1;
        }
    }

    /// <summary>/health/live (the process runs) and /health/ready (all checks, e.g. the database).</summary>
    public static WebApplication MapHealthEndpoints(this WebApplication app)
    {
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
        app.MapHealthChecks("/health/ready");
        return app;
    }
}
