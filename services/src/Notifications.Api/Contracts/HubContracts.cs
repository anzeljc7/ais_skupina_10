using System.Text.Json.Serialization;
using Insurance.Events;

namespace Notifications.Api.Contracts;

// Server to client events on /hubs/customer (API-CONTRACT.md section 8; frontend/portal models.ts HubEvents).
// The event name is the SignalR method, the content one JSON object.

public static class HubEvents
{
    public const string ApplicationUpdated = nameof(ApplicationUpdated);
    public const string SupplementRequested = nameof(SupplementRequested);
    public const string OfferReady = nameof(OfferReady);
    public const string PolicyIssued = nameof(PolicyIssued);
    public const string ApplicationRejected = nameof(ApplicationRejected);
    public const string ApplicationClosed = nameof(ApplicationClosed);
    public const string OfferExpired = nameof(OfferExpired);
    public const string MessageReceived = nameof(MessageReceived);
}

/// <summary>A processing step finished; vehicle once the data are extracted.</summary>
public sealed record ApplicationUpdated(
    Guid ApplicationId,
    string Status,
    string Progress,
    string Text,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] EventVehicle? Vehicle,
    DateTimeOffset OccurredAt);

public sealed record SupplementRequested(Guid ApplicationId, SupplementRequest Request, DateTimeOffset OccurredAt);

public sealed record SupplementRequest(int Round, int MaxRounds, DateTimeOffset Deadline, string Message, IReadOnlyList<MissingDocument> Missing);

public sealed record MissingDocument(string Slot, string Label, string Reason);

public sealed record OfferReady(Guid ApplicationId, Offer Offer, DateTimeOffset OccurredAt);

/// <summary>The offer as the customer sees it; amounts are strings with two decimals.</summary>
public sealed record Offer(
    string Number,
    string Mtpl,
    string Casco,
    string Total,
    DateOnly ValidUntil,
    string Tariff,
    string RulesVersion,
    IReadOnlyList<string> Considered,
    string Justification);

public sealed record PolicyIssued(Guid ApplicationId, Policy Policy, DateTimeOffset OccurredAt);

public sealed record Policy(string Number, DateOnly ValidFrom, DateOnly ValidTo, string FileName);

public sealed record ApplicationRejected(Guid ApplicationId, string Reason, DateTimeOffset OccurredAt);

/// <summary>ApplicationClosed and OfferExpired: only which application and when.</summary>
public sealed record ApplicationEnded(Guid ApplicationId, DateTimeOffset OccurredAt);
