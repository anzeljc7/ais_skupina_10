using System.Collections.Frozen;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Registries.Api.Domain;

namespace Registries.Api.Data;

public sealed class RegistryDataOptions
{
    public const string Section = "RegistryData";

    /// <summary>Folder with vehicle_register.json, claims_history.json and value_catalog.json; relative paths are resolved against the app folder.</summary>
    public string Directory { get; set; } = "Data";
}

/// <summary>Loads the registries from JSON files once at startup; afterwards they are immutable.</summary>
public sealed class JsonRegistryRepository : IRegistryRepository
{
    private static readonly JsonSerializerOptions SnakeCase = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private readonly FrozenDictionary<string, Vehicle> _vehicles;
    private readonly FrozenDictionary<string, ClaimsRecord> _claims;
    private readonly FrozenDictionary<string, int> _catalog;

    public JsonRegistryRepository(IOptions<RegistryDataOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var dir = Path.IsPathRooted(options.Value.Directory)
            ? options.Value.Directory
            : Path.Combine(AppContext.BaseDirectory, options.Value.Directory);

        _vehicles = Read<Dictionary<string, VehicleRow>>(dir, "vehicle_register.json")
            .ToFrozenDictionary(
                kv => Normalize(kv.Key),
                kv => new Vehicle(Normalize(kv.Key), kv.Value.Vin, kv.Value.Make, kv.Value.Model,
                    kv.Value.FirstRegistration, kv.Value.PowerKw, kv.Value.Owner, kv.Value.User));
        _claims = Read<Dictionary<string, ClaimsRow>>(dir, "claims_history.json")
            .ToFrozenDictionary(kv => kv.Key, kv => new ClaimsRecord(kv.Value.PremiumClass, kv.Value.Claims));
        _catalog = Read<Dictionary<string, int>>(dir, "value_catalog.json")
            .ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
        Counts = new RegistryCounts(_vehicles.Count, _claims.Count, _catalog.Count);
    }

    public RegistryCounts Counts { get; }

    public static string Normalize(string registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        return registration.Trim().ToUpperInvariant();
    }

    public Vehicle? FindVehicle(string registration) => _vehicles.GetValueOrDefault(Normalize(registration));

    public IReadOnlyList<Vehicle> FindVehiclesByVin(string vin) =>
        _vehicles.Values.Where(v => string.Equals(v.Vin, vin.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();

    public ClaimsRecord? FindClaimsRecord(string customerId) => _claims.GetValueOrDefault(customerId.Trim());

    public int? FindNewPrice(string make, string model) =>
        _catalog.TryGetValue($"{make.Trim()} {model.Trim()}", out var price) ? price : null;

    private static T Read<T>(string dir, string file)
    {
        var path = Path.Combine(dir, file);
        using var stream = File.OpenRead(path);
        return JsonSerializer.Deserialize<T>(stream, SnakeCase)
               ?? throw new InvalidDataException($"{path} is empty");
    }

    private sealed record VehicleRow(string Vin, string Make, string Model, DateOnly FirstRegistration, int PowerKw, string Owner, string? User);

    private sealed record ClaimsRow(int PremiumClass, List<DateOnly> Claims);
}
