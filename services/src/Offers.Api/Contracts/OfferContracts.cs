using System.Text.Json.Serialization;

namespace Offers.Api.Contracts;

/// <summary>
/// Step "Sestavi in preveri ponudbo" (T_ponudba): the premium as Premium calculated it, the justification agent's text
/// and the rules version of the decision table. Owner is the customer (subject of the token) when there is one; customer
/// and vehicle come from the extracted data and only appear in the document. Fields are nullable so that a missing one
/// is a validation error.
/// </summary>
public sealed record CreateOfferRequest(
    Guid? ApplicationId,
    string? Owner,
    PremiumRecord? Premium,
    string? Justification,
    string? RulesVersion,
    CustomerInfo? Customer,
    VehicleInfo? Vehicle,
    bool Reviewed = false);

/// <summary>Response of Premium (POST /api/v1/premiums/calculate): amounts as strings, breakdown as numbers.</summary>
public sealed record PremiumRecord(string? Mtpl, string? Casco, string? Total, PremiumBreakdown? Breakdown, string? Tariff);

public sealed record PremiumBreakdown(
    decimal MtplBase,
    int PremiumClass,
    decimal ClassFactor,
    bool YoungDriver,
    decimal YoungDriverFactor,
    CascoBreakdown? Casco);

public sealed record CascoBreakdown(decimal SumInsured, int VehicleAge, decimal CascoRate, int Deductible, decimal DeductibleFactor);

public sealed record CustomerInfo(string? Name);

public sealed record VehicleInfo(
    string? Make,
    string? Model,
    string? Registration,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? PowerKw = null);

/// <summary>
/// The offer: what the customer sees (number to justification), the status in Offers (PONUDBA, SPREJETA), whether the
/// justification is the agent's or the template's, and the customer, vehicle and owner for the process and Policies.
/// </summary>
public sealed record OfferResponse(
    string Number,
    Guid ApplicationId,
    string? Owner,
    string Status,
    string InsuranceType,
    int? Deductible,
    string Mtpl,
    string Casco,
    string Total,
    DateOnly ValidUntil,
    string Tariff,
    string RulesVersion,
    IReadOnlyList<string> Considered,
    string Justification,
    string JustificationSource,
    VehicleInfo? Vehicle,
    bool Reviewed,
    DateTimeOffset CreatedAt,
    DateTimeOffset? AcceptedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CustomerInfo? Customer = null);

/// <summary>The customer accepts the offer in the portal; the terms must be accepted.</summary>
public sealed record AcceptanceRequest(string? OfferNumber, bool? TermsAccepted);
