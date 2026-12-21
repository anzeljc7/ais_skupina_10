using System.Text.Json.Serialization;

namespace Policies.Api.Contracts;

/// <summary>Step "Izdaj polico" (T_polica): the policy for the application's accepted offer.</summary>
public sealed record IssuePolicyRequest(Guid? ApplicationId, string? OfferNumber);

/// <summary>
/// The policy: number, period (from the day after issue, one year) and file name as the customer sees them, and the cover
/// and premium taken over from the accepted offer.
/// </summary>
public sealed record PolicyResponse(
    string Number,
    Guid ApplicationId,
    string OfferNumber,
    string? Owner,
    DateOnly ValidFrom,
    DateOnly ValidTo,
    string FileName,
    string InsuranceType,
    int? Deductible,
    string Mtpl,
    string Casco,
    string Total,
    string Tariff,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PartyInfo? Customer,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VehicleInfo? Vehicle,
    DateTimeOffset IssuedAt);

public sealed record PartyInfo(string? Name);

public sealed record VehicleInfo(string? Make, string? Model, string? Registration);

/// <summary>The offer as Offers returns it (GET /api/v1/offers/{number}); only what the policy needs.</summary>
public sealed record AcceptedOffer(
    string Number,
    Guid ApplicationId,
    string? Owner,
    string Status,
    string InsuranceType,
    int? Deductible,
    string Mtpl,
    string Casco,
    string Total,
    string Tariff,
    VehicleInfo? Vehicle,
    PartyInfo? Customer);
