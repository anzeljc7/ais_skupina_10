using System.Globalization;
using System.Text.Json;
using Insurance.Common;
using Insurance.Events;
using Notifications.Api.Contracts;

namespace Notifications.Api.Domain;

/// <summary>What the customer is told about an application event: a live event for the portal and a message for the inbox.</summary>
public sealed record Notice(LiveEvent? Live, NewMessage? Message);

/// <summary>A SignalR event: method name and its one argument.</summary>
public sealed record LiveEvent(string Name, object Content);

public sealed record NewMessage(string Kind, string Subject, string Body);

/// <summary>
/// Turns application events into what the customer sees (API-CONTRACT.md sections 7 and 8; texts as in the portal's
/// simulator). Processing steps become ApplicationUpdated; milestones become their own event and a message. What the
/// customer did itself (submission, supplement, acceptance) is not reported back: the portal already shows it from the
/// REST answer, and a second history entry would repeat it. Applications without an owner have no one to tell.
/// </summary>
public static class CustomerNotices
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    /// <summary>The notice for an event, or null when the customer is not told; a malformed payload throws JsonException.</summary>
    public static Notice? For(ApplicationEvent e)
    {
        if (e.Owner is null)
        {
            return null;
        }

        var vehicle = VehicleName(e.Vehicle);
        switch (e.Type)
        {
            case "CaseFileCreated" or "ExtractedDataRecorded" or "VehicleAssessmentRecorded":
                return e is { Progress: { } progress, Text: { } text }
                    ? new Notice(new LiveEvent(HubEvents.ApplicationUpdated,
                        new ApplicationUpdated(e.ApplicationId, e.Status, progress, text, e.Vehicle, e.OccurredAt)), null)
                    : null;

            case "SupplementRequested":
            {
                var request = Read<SupplementRequest>(e.Payload);
                var what = request.Missing.Count switch
                {
                    0 => "dodatne podatke",
                    1 => request.Missing[0].Label.ToLowerInvariant(),
                    _ => "nekaj dokumentov",
                };
                return new Notice(
                    new LiveEvent(HubEvents.SupplementRequested, new SupplementRequested(e.ApplicationId, request, e.OccurredAt)),
                    new NewMessage(MessageKinds.Supplement, $"Za {vehicle} potrebujemo še {what}",
                        $"{request.Message} Dopolnitev oddajte v portalu do {SlovenianFormat.Date(request.Deadline)}."));
            }

            case "OfferSent":
            {
                var offer = Read<OfferPayload>(e.Payload).Offer;
                var cover = Amount(offer.Casco) > 0 ? "AO in kasko" : "obvezno zavarovanje (AO)";
                return new Notice(
                    new LiveEvent(HubEvents.OfferReady, new OfferReady(e.ApplicationId, offer, e.OccurredAt)),
                    new NewMessage(MessageKinds.Offer, $"Ponudba za {vehicle} je pripravljena",
                        $"Pripravili smo ponudbo za {cover}: {SlovenianFormat.Money(Amount(offer.Total))} na leto. " +
                        $"Ponudba velja do {SlovenianFormat.Date(offer.ValidUntil)}."));
            }

            case "PolicyIssued":
            {
                var policy = Read<PolicyPayload>(e.Payload).Policy;
                return new Notice(
                    new LiveEvent(HubEvents.PolicyIssued, new PolicyIssued(e.ApplicationId, policy, e.OccurredAt)),
                    new NewMessage(MessageKinds.Policy, $"Polica za {vehicle} je pripravljena",
                        $"Zavarovanje velja od {SlovenianFormat.Date(policy.ValidFrom)} do {SlovenianFormat.Date(policy.ValidTo)}. " +
                        $"Polico {policy.Number} lahko prenesete v portalu."));
            }

            case "ApplicationRejected":
            {
                var reason = Read<RejectionPayload>(e.Payload).Reason;
                return new Notice(
                    new LiveEvent(HubEvents.ApplicationRejected, new ApplicationRejected(e.ApplicationId, reason, e.OccurredAt)),
                    new NewMessage(MessageKinds.Rejection, $"Vloge za {vehicle} ne moremo obravnavati", reason));
            }

            case "ApplicationClosed":
                return new Notice(
                    new LiveEvent(HubEvents.ApplicationClosed, new ApplicationEnded(e.ApplicationId, e.OccurredAt)),
                    new NewMessage(MessageKinds.Closed, $"Vloga za {vehicle} je zaprta",
                        "Dopolnitve v roku nismo prejeli, zato smo vlogo zaprli. Novo vlogo lahko oddate kadar koli."));

            case "OfferExpired":
                return new Notice(
                    new LiveEvent(HubEvents.OfferExpired, new ApplicationEnded(e.ApplicationId, e.OccurredAt)),
                    new NewMessage(MessageKinds.Expired, $"Ponudba za {vehicle} je potekla",
                        "Ponudbe niste sprejeli v 30 dneh, zato je potekla. Za novo ponudbo oddajte novo vlogo."));

            default:
                return null;
        }
    }

    /// <summary>"Škoda Octavia", or "vaše vozilo" before the data are extracted.</summary>
    public static string VehicleName(EventVehicle? vehicle) =>
        vehicle is { Make.Length: > 0 } ? $"{vehicle.Make} {vehicle.Model}".Trim() : "vaše vozilo";

    private sealed record OfferPayload(Offer Offer);

    private sealed record PolicyPayload(Policy Policy);

    private sealed record RejectionPayload(string Reason);

    private static T Read<T>(JsonElement payload) => payload.Deserialize<T>(Json) ?? throw new JsonException($"empty {typeof(T).Name}");

    private static decimal Amount(string amount) =>
        decimal.TryParse(amount, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            ? value
            : throw new JsonException($"not an amount: {amount}");
}
