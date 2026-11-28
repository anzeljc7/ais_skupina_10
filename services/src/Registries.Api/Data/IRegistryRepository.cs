using Registries.Api.Domain;

namespace Registries.Api.Data;

/// <summary>
/// Read-only access to the simulated registries. The JSON implementation can be replaced
/// (e.g. by PostgreSQL) without touching the endpoints or the verification logic.
/// </summary>
public interface IRegistryRepository
{
    Vehicle? FindVehicle(string registration);

    IReadOnlyList<Vehicle> FindVehiclesByVin(string vin);

    ClaimsRecord? FindClaimsRecord(string customerId);

    /// <summary>New price from the value catalog, or null when the make and model are not in the catalog.</summary>
    int? FindNewPrice(string make, string model);

    RegistryCounts Counts { get; }
}

public sealed record RegistryCounts(int Vehicles, int ClaimsRecords, int CatalogEntries);
