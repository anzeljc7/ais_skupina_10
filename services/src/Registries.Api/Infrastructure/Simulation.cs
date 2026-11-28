using Microsoft.Extensions.Options;

namespace Registries.Api.Infrastructure;

/// <summary>
/// Failure simulation for the test set (case V30: "the vehicle register is unavailable even after retries").
/// Lookups of the listed registrations answer 503, as an unavailable external system would.
/// </summary>
public sealed class SimulationOptions
{
    public const string Section = "Simulation";

    public string[] UnavailableRegistrations { get; set; } = [];
}

public sealed class FailureSimulator(IOptions<SimulationOptions> options)
{
    private readonly HashSet<string> _unavailable = options.Value.UnavailableRegistrations
        .Select(Data.JsonRegistryRepository.Normalize)
        .ToHashSet(StringComparer.Ordinal);

    public bool IsUnavailable(string? registration) =>
        registration is not null && _unavailable.Contains(Data.JsonRegistryRepository.Normalize(registration));
}
