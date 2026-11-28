using System.Globalization;
using Premium.Api.Domain;

namespace Premium.Api.Contracts;

// Request fields are nullable so that a missing field is reported as a validation error
// instead of silently becoming 0 or 0001-01-01.

/// <summary>Input for the annual premium. Dates are ISO 8601 (yyyy-MM-dd).</summary>
public sealed record PremiumRequest(
    DateOnly? CalculationDate,
    DriverDto? Driver,
    VehicleDto? Vehicle,
    int? PremiumClass,
    CascoDto? Casco);

public sealed record DriverDto(DateOnly? BirthDate, DateOnly? LicenseDate);

public sealed record VehicleDto(int? PowerKw, DateOnly? FirstRegistration);

/// <summary>Casco cover; omit or send null for MTPL only.</summary>
public sealed record CascoDto(decimal? SumInsured, int? Deductible);

/// <summary>Amounts are strings with exactly two decimals so that no client loses precision.</summary>
public sealed record PremiumResponse(string Mtpl, string Casco, string Total, PremiumBreakdown Breakdown, string Tariff)
{
    public static PremiumResponse From(PremiumCalculation c) =>
        new(Money(c.Mtpl), Money(c.Casco), Money(c.Total), c.Breakdown, c.Tariff);

    private static string Money(decimal amount) => amount.ToString("F2", CultureInfo.InvariantCulture);
}

public static class PremiumRequestValidator
{
    /// <summary>Returns validation errors (empty when valid) and the domain input when valid.</summary>
    public static (Dictionary<string, string[]> Errors, PremiumInput? Input) Validate(PremiumRequest? r)
    {
        var errors = new Dictionary<string, string[]>();
        void Add(string field, string message) => errors[field] = [message];

        if (r is null)
        {
            Add("body", "request body is required");
            return (errors, null);
        }

        if (r.CalculationDate is null) Add("calculationDate", "is required");
        if (r.Driver?.BirthDate is null) Add("driver.birthDate", "is required");
        if (r.Driver?.LicenseDate is null) Add("driver.licenseDate", "is required");
        if (r.Vehicle?.PowerKw is null) Add("vehicle.powerKw", "is required");
        else if (r.Vehicle.PowerKw <= 0) Add("vehicle.powerKw", "must be positive");
        if (r.PremiumClass is { } pc && (pc < Tariff.MinClass || pc > Tariff.MaxClass))
        {
            Add("premiumClass", $"must be between {Tariff.MinClass} and {Tariff.MaxClass}");
        }

        if (r.CalculationDate is { } on)
        {
            if (r.Driver?.BirthDate > on) Add("driver.birthDate", "must not be after calculationDate");
            if (r.Driver?.LicenseDate > on) Add("driver.licenseDate", "must not be after calculationDate");
            if (r.Vehicle?.FirstRegistration > on) Add("vehicle.firstRegistration", "must not be after calculationDate");
        }

        if (r.Casco is { } c)
        {
            if (c.SumInsured is null) Add("casco.sumInsured", "is required");
            else if (c.SumInsured <= 0) Add("casco.sumInsured", "must be positive");
            if (c.Deductible is null) Add("casco.deductible", "is required");
            else if (!Tariff.DeductibleFactors.ContainsKey(c.Deductible.Value)) Add("casco.deductible", "must be 0, 1 or 2");
            if (r.Vehicle?.FirstRegistration is null) Add("vehicle.firstRegistration", "is required for casco");
        }

        if (errors.Count > 0)
        {
            return (errors, null);
        }

        var casco = r.Casco is { } cc
            ? new CascoInput(cc.SumInsured!.Value, cc.Deductible!.Value, r.Vehicle!.FirstRegistration!.Value)
            : null;
        var input = new PremiumInput(r.CalculationDate!.Value, r.Driver!.BirthDate!.Value, r.Driver.LicenseDate!.Value,
            r.Vehicle!.PowerKw!.Value, r.PremiumClass, casco);
        return (errors, input);
    }
}
