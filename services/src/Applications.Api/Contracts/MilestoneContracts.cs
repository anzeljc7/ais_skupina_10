using System.Text.Json.Serialization;

namespace Applications.Api.Contracts;

// Milestones of the process the customer sees (docs/documents/nacrt-storitev.md, "Tok vloge"). The process (and Offers
// for the acceptance) reports them; Applications checks the transition, keeps the snapshot and writes the event.

/// <summary>
/// S_dop: the process asks for a supplement. Round is the supplement round (1 to 3); missing are the intake agent's codes
/// (or slot names); comment is the technician's text; requestedBy agent or tehnik.
/// </summary>
public sealed record SupplementRequestInput(int Round, IReadOnlyList<string>? Missing, string? Comment, string? RequestedBy);

/// <summary>
/// I_ponudba: the offer as Offers made it (amounts are strings with two decimals). Vehicle names the vehicle when the
/// extracted data do not; reviewed tells that a technician reviewed the application.
/// </summary>
public sealed record OfferInput(
    string Number,
    string Mtpl,
    string Casco,
    string Total,
    DateOnly ValidUntil,
    string Tariff,
    string RulesVersion,
    IReadOnlyList<string>? Considered,
    string Justification,
    VehicleSummary? Vehicle,
    bool Reviewed = false);

/// <summary>The offer as kept in the application: what the customer sees and the vehicle the process reported.</summary>
public sealed record OfferSnapshot(
    string Number,
    string Mtpl,
    string Casco,
    string Total,
    DateOnly ValidUntil,
    string Tariff,
    string RulesVersion,
    IReadOnlyList<string> Considered,
    string Justification,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VehicleSummary? Vehicle);

/// <summary>Offers: the customer accepted this offer.</summary>
public sealed record OfferAcceptanceInput(string OfferNumber);

/// <summary>E_sklenjeno: the policy Policies issued.</summary>
public sealed record PolicyInput(string Number, DateOnly ValidFrom, DateOnly ValidTo, string FileName);

/// <summary>S_zavrni: the technician rejected the application; reason is for the customer.</summary>
public sealed record RejectionInput(string? Reason);

/// <summary>Status after the milestone; changed is false for a repeated milestone (e.g. a retried connector).</summary>
public sealed record MilestoneResponse(Guid Id, string Status, bool Changed);
