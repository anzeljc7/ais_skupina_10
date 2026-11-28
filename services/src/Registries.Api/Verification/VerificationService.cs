using System.Globalization;
using Registries.Api.Data;
using Registries.Api.Domain;

namespace Registries.Api.Verification;

/// <summary>
/// Step 4 of the TO-BE process: compares the extracted application with the registries and returns facts
/// and mismatches with evidence. It does NOT decide flags or the route; that is done by the DMN tables.
/// Kept in its own folder and dependent only on <see cref="IRegistryRepository"/>, so it can be moved into
/// a separate service later without changes. Mirrors determine_facts in test-cases/calculator (registry part).
/// </summary>
public sealed class VerificationService(IRegistryRepository registry)
{
    /// <summary>Premium class used when the claims history has no record (tariff starting class).</summary>
    public const int StartingClass = 14;

    public VerificationResult Verify(VerificationInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var mismatches = new List<Mismatch>();
        var vehicle = registry.FindVehicle(input.Registration);

        bool? vinMatch = null, applicantEligible = null, technicalMatch = null;
        int? vehicleAge = null;
        if (vehicle is null)
        {
            // second lookup by VIN: helps the underwriter see whether only the registration is wrong
            var byVin = registry.FindVehiclesByVin(input.Vin);
            mismatches.Add(new Mismatch("registration", input.Registration,
                byVin.Count > 0 ? byVin[0].Registration : null, Sources.VehicleRegister,
                byVin.Count > 0 ? "registration not found; the VIN is registered under another registration" : "registration not found"));
        }
        else
        {
            vinMatch = vehicle.Vin == input.Vin;
            if (!vinMatch.Value)
            {
                mismatches.Add(new Mismatch("vin", input.Vin, vehicle.Vin, Sources.VehicleRegister, null));
            }

            applicantEligible = input.CustomerId == vehicle.Owner || input.CustomerId == vehicle.User;
            if (!applicantEligible.Value)
            {
                mismatches.Add(new Mismatch("customerId", input.CustomerId,
                    vehicle.User is null ? vehicle.Owner : $"{vehicle.Owner}, {vehicle.User}", Sources.VehicleRegister,
                    "applicant is neither the owner nor the registered user"));
            }

            var powerMatch = vehicle.PowerKw == input.PowerKw;
            var firstRegistrationMatch = vehicle.FirstRegistration == input.FirstRegistration;
            technicalMatch = powerMatch && firstRegistrationMatch;
            if (!powerMatch)
            {
                mismatches.Add(new Mismatch("powerKw", Text(input.PowerKw), Text(vehicle.PowerKw), Sources.VehicleRegister, null));
            }

            if (!firstRegistrationMatch)
            {
                mismatches.Add(new Mismatch("firstRegistration", Text(input.FirstRegistration), Text(vehicle.FirstRegistration),
                    Sources.VehicleRegister, null));
            }

            vehicleAge = Dates.FullYears(vehicle.FirstRegistration, input.ApplicationDate);
        }

        var history = ClaimsHistory.From(registry.FindClaimsRecord(input.CustomerId), input.ApplicationDate);
        var cert = input.Certificate;
        var foreignOrUnrecorded = cert is not null && (cert.Foreign || !history.Exists);
        var certificateMatch = cert is null || cert.Foreign || !history.Exists
                               || (cert.PremiumClass == history.PremiumClass && cert.Claims5Years == history.Claims5Years);
        if (cert is not null && !cert.Foreign && history.Exists)
        {
            if (cert.PremiumClass != history.PremiumClass)
            {
                mismatches.Add(new Mismatch("certificate.premiumClass", Text(cert.PremiumClass), Text(history.PremiumClass!.Value),
                    Sources.ClaimsHistory, null));
            }

            if (cert.Claims5Years != history.Claims5Years)
            {
                mismatches.Add(new Mismatch("certificate.claims5Years", Text(cert.Claims5Years), Text(history.Claims5Years),
                    Sources.ClaimsHistory, null));
            }
        }

        return new VerificationResult(
            VehicleInRegister: vehicle is not null,
            VinMatch: vinMatch,
            ApplicantEligible: applicantEligible,
            TechnicalMatch: technicalMatch,
            VehicleAge: vehicleAge,
            ClaimsHistory: history,
            PremiumClass: history.Exists ? history.PremiumClass!.Value : StartingClass,
            CertificateSubmitted: cert is not null,
            CertificateForeignOrUnrecorded: foreignOrUnrecorded,
            CertificateMatch: certificateMatch,
            Mismatches: mismatches);
    }

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Text(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

public static class Sources
{
    public const string VehicleRegister = "vehicle_register";
    public const string ClaimsHistory = "claims_history";
}

public sealed record VerificationInput(
    DateOnly ApplicationDate,
    string CustomerId,
    string Registration,
    string Vin,
    int PowerKw,
    DateOnly FirstRegistration,
    CertificateInput? Certificate);

public sealed record CertificateInput(int PremiumClass, int Claims5Years, bool Foreign);

/// <summary>Facts for the DMN table "Flags" and mismatches with evidence for the underwriter.</summary>
public sealed record VerificationResult(
    bool VehicleInRegister,
    bool? VinMatch,
    bool? ApplicantEligible,
    bool? TechnicalMatch,
    int? VehicleAge,
    ClaimsHistory ClaimsHistory,
    int PremiumClass,
    bool CertificateSubmitted,
    bool CertificateForeignOrUnrecorded,
    bool CertificateMatch,
    IReadOnlyList<Mismatch> Mismatches);

/// <summary>One field that differs between the application and a registry.</summary>
public sealed record Mismatch(string Field, string ApplicationValue, string? RegisterValue, string Source, string? Note);
