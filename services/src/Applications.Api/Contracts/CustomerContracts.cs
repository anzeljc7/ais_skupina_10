using System.Text.Json.Serialization;

namespace Applications.Api.Contracts;

// The customer's view of an application (customer portal, API-CONTRACT.md section 4.1; frontend/portal models.ts).
// Optional parts are left out when they do not exist.

/// <summary>
/// An application as the customer sees it: status, processing step, documents, history in the customer's language and,
/// when they exist, the supplement request, the offer, the policy and the reason of a rejection.
/// </summary>
public sealed record CustomerApplication(
    Guid Id,
    string Reference,
    DateTimeOffset CreatedAt,
    string? InsuranceType,
    int? Deductible,
    VehicleSummary Vehicle,
    string Status,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Progress,
    bool Reviewed,
    IReadOnlyList<CustomerDocument> Documents,
    IReadOnlyList<HistoryEntry> History,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SupplementRequestView? Supplement,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] OfferView? Offer,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PolicyView? Policy,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RejectionView? Rejection);

public sealed record CustomerApplicationList(IReadOnlyList<CustomerApplication> Items);

/// <summary>Make, model and registration; empty strings until the data are extracted from the documents.</summary>
public sealed record VehicleSummary(string Make, string Model, string Registration)
{
    public static readonly VehicleSummary Unknown = new("", "", "");
}

public sealed record CustomerDocument(
    Guid Id,
    int Round,
    string Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? View,
    string FileName,
    int SizeBytes,
    string MediaType);

public sealed record HistoryEntry(DateTimeOffset At, string Text);

/// <summary>What the process asks for: slot is the multipart part the customer uploads into.</summary>
public sealed record SupplementRequestView(int Round, int MaxRounds, DateTimeOffset Deadline, string Message, IReadOnlyList<MissingDocument> Missing);

public sealed record MissingDocument(string Slot, string Label, string Reason);

/// <summary>The offer as sent to the customer; amounts are strings with two decimals.</summary>
public sealed record OfferView(
    string Number,
    string Mtpl,
    string Casco,
    string Total,
    DateOnly ValidUntil,
    string Tariff,
    string RulesVersion,
    IReadOnlyList<string> Considered,
    string Justification);

public sealed record PolicyView(string Number, DateOnly ValidFrom, DateOnly ValidTo, string FileName);

public sealed record RejectionView(string Reason);
