using Microsoft.Extensions.Diagnostics.HealthChecks;
using Registries.Api.Data;

namespace Registries.Api.Infrastructure;

/// <summary>Ready when all three registries are loaded and non-empty.</summary>
public sealed class RegistryHealthCheck(IRegistryRepository repository) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var c = repository.Counts;
        var data = new Dictionary<string, object>
        {
            ["vehicles"] = c.Vehicles, ["claimsRecords"] = c.ClaimsRecords, ["catalogEntries"] = c.CatalogEntries,
        };
        return Task.FromResult(c is { Vehicles: > 0, ClaimsRecords: > 0, CatalogEntries: > 0 }
            ? HealthCheckResult.Healthy("registries loaded", data)
            : HealthCheckResult.Unhealthy("a registry is empty", data: data));
    }
}
