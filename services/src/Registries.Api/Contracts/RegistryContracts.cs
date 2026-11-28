using Registries.Api.Domain;
using Registries.Api.Verification;

namespace Registries.Api.Contracts;

// Request fields are nullable so that a missing field is reported as a validation error.

public sealed record VehicleResponse(
    string Registration,
    string Vin,
    string Make,
    string Model,
    DateOnly FirstRegistration,
    int PowerKw,
    string Owner,
    string? User)
{
    public static VehicleResponse From(Vehicle v) =>
        new(v.Registration, v.Vin, v.Make, v.Model, v.FirstRegistration, v.PowerKw, v.Owner, v.User);
}

public sealed record ValueEstimateRequest(
    string? Make,
    string? Model,
    DateOnly? FirstRegistration,
    int? Km,
    string? Condition,
    DateOnly? AsOf);

public sealed record ValueEstimateResponse(int Value, ValueEstimate Breakdown);

public sealed record VerificationRequest(
    DateOnly? ApplicationDate,
    CustomerDto? Customer,
    VehicleDto? Vehicle,
    CertificateDto? Certificate);

public sealed record CustomerDto(string? Id);

public sealed record VehicleDto(string? Registration, string? Vin, int? PowerKw, DateOnly? FirstRegistration);

/// <summary>Claims history certificate as submitted by the customer; omit or send null when none was submitted.</summary>
public sealed record CertificateDto(int? PremiumClass, int? Claims5Years, bool? Foreign);

public static class RequestValidator
{
    public static Dictionary<string, string[]> Validate(ValueEstimateRequest? r)
    {
        var e = new Dictionary<string, string[]>();
        if (r is null)
        {
            e["body"] = ["request body is required"];
            return e;
        }

        if (string.IsNullOrWhiteSpace(r.Make)) e["make"] = ["is required"];
        if (string.IsNullOrWhiteSpace(r.Model)) e["model"] = ["is required"];
        if (r.FirstRegistration is null) e["firstRegistration"] = ["is required"];
        if (r.AsOf is null) e["asOf"] = ["is required"];
        if (r.Km is null) e["km"] = ["is required"];
        else if (r.Km < 0) e["km"] = ["must not be negative"];
        if (r.Condition is null) e["condition"] = ["is required"];
        else if (!ValueEstimator.ConditionFactors.ContainsKey(r.Condition))
        {
            e["condition"] = [$"must be one of: {string.Join(", ", ValueEstimator.ConditionFactors.Keys)}"];
        }

        if (r.FirstRegistration > r.AsOf) e["firstRegistration"] = ["must not be after asOf"];
        return e;
    }

    public static (Dictionary<string, string[]> Errors, VerificationInput? Input) Validate(VerificationRequest? r)
    {
        var e = new Dictionary<string, string[]>();
        if (r is null)
        {
            e["body"] = ["request body is required"];
            return (e, null);
        }

        if (r.ApplicationDate is null) e["applicationDate"] = ["is required"];
        if (string.IsNullOrWhiteSpace(r.Customer?.Id)) e["customer.id"] = ["is required"];
        if (string.IsNullOrWhiteSpace(r.Vehicle?.Registration)) e["vehicle.registration"] = ["is required"];
        if (string.IsNullOrWhiteSpace(r.Vehicle?.Vin)) e["vehicle.vin"] = ["is required"];
        if (r.Vehicle?.PowerKw is null) e["vehicle.powerKw"] = ["is required"];
        if (r.Vehicle?.FirstRegistration is null) e["vehicle.firstRegistration"] = ["is required"];
        if (r.Certificate is { } c)
        {
            if (c.PremiumClass is null) e["certificate.premiumClass"] = ["is required"];
            else if (c.PremiumClass is < 1 or > 20) e["certificate.premiumClass"] = ["must be between 1 and 20"];
            if (c.Claims5Years is null) e["certificate.claims5Years"] = ["is required"];
            else if (c.Claims5Years < 0) e["certificate.claims5Years"] = ["must not be negative"];
        }

        if (e.Count > 0)
        {
            return (e, null);
        }

        var cert = r.Certificate is { } cc ? new CertificateInput(cc.PremiumClass!.Value, cc.Claims5Years!.Value, cc.Foreign ?? false) : null;
        return (e, new VerificationInput(r.ApplicationDate!.Value, r.Customer!.Id!.Trim(), r.Vehicle!.Registration!,
            r.Vehicle.Vin!.Trim(), r.Vehicle.PowerKw!.Value, r.Vehicle.FirstRegistration!.Value, cert));
    }
}
