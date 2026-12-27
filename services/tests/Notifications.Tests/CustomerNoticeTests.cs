using System.Text.Json;
using Notifications.Api.Contracts;
using Notifications.Api.Domain;
using static Notifications.Tests.TestEvents;

namespace Notifications.Tests;

/// <summary>What the customer is told about each application event (API-CONTRACT.md sections 7 and 8).</summary>
public sealed class CustomerNoticeTests
{
    private const string Owner = "c0ffee00-0000-4000-8000-000000000001";
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string TwoPhotos =
        """[{"slot": "foto_zadaj", "label": "Fotografija zadaj", "reason": "pretemna"}, {"slot": "foto_levo", "label": "Fotografija levo", "reason": "manjka"}]""";

    [Fact]
    public void A_processing_step_updates_the_application_without_a_message()
    {
        var e = Of("ExtractedDataRecorded", Owner, progress: "podatki", text: "Podatki iz dokumentov prebrani", vehicle: Octavia);

        var notice = CustomerNotices.For(e)!;

        Assert.Null(notice.Message);
        Assert.Equal(HubEvents.ApplicationUpdated, notice.Live!.Name);
        Assert.Equal(new ApplicationUpdated(e.ApplicationId, "V_OBRAVNAVI", "podatki", "Podatki iz dokumentov prebrani", Octavia, e.OccurredAt),
            notice.Live.Content);
    }

    [Fact]
    public void A_supplement_request_names_the_missing_document_and_the_deadline()
    {
        var notice = CustomerNotices.For(Supplement(Owner, Certificate, vehicle: Octavia))!;

        Assert.Equal(HubEvents.SupplementRequested, notice.Live!.Name);
        var request = ((SupplementRequested)notice.Live.Content).Request;
        Assert.Equal((1, 3, "potrdilo_o_skodnem_dogajanju"), (request.Round, request.MaxRounds, request.Missing.Single().Slot));
        Assert.Equal(new NewMessage("supplement", "Za Škoda Octavia potrebujemo še potrdilo o škodnem dogajanju",
            "Za izračun premije potrebujemo še potrdilo o škodnem dogajanju vaše dosedanje zavarovalnice. " +
            "Dopolnitev oddajte v portalu do 15. 12. 2026."), notice.Message);
    }

    [Theory]
    [InlineData("[]", "Za vaše vozilo potrebujemo še dodatne podatke")]
    [InlineData(TwoPhotos, "Za vaše vozilo potrebujemo še nekaj dokumentov")]
    public void A_supplement_subject_before_the_data_are_extracted(string missing, string subject) =>
        Assert.Equal(subject, CustomerNotices.For(Supplement(Owner, missing))!.Message!.Subject);

    [Fact]
    public void A_deadline_is_the_day_in_slovenia()
    {
        var notice = CustomerNotices.For(Supplement(Owner, Certificate, deadline: "2026-12-15T23:30:00+00:00"))!;

        Assert.EndsWith("do 16. 12. 2026.", notice.Message!.Body, StringComparison.Ordinal);
    }

    [Fact]
    public void An_offer_tells_the_premium_and_validity()
    {
        var e = Offer(Owner);

        var notice = CustomerNotices.For(e)!;

        Assert.Equal(new NewMessage("offer", "Ponudba za Škoda Octavia je pripravljena",
            "Pripravili smo ponudbo za AO in kasko: 857,90 EUR na leto. Ponudba velja do 1. 1. 2027."), notice.Message);
        var ready = (OfferReady)notice.Live!.Content;
        Assert.Equal(("PON-2026-0142", "857.90", new DateOnly(2027, 1, 1)), (ready.Offer.Number, ready.Offer.Total, ready.Offer.ValidUntil));
        // the offer as the portal knows it: no vehicle inside
        var json = JsonSerializer.SerializeToElement(ready, Web);
        Assert.False(json.GetProperty("offer").TryGetProperty("vehicle", out _));
    }

    [Fact]
    public void An_offer_for_mtpl_only_says_so()
    {
        var notice = CustomerNotices.For(Offer(Owner, casco: "0.00", total: "1225.50"))!;

        Assert.Equal("Pripravili smo ponudbo za obvezno zavarovanje (AO): 1.225,50 EUR na leto. Ponudba velja do 1. 1. 2027.",
            notice.Message!.Body);
    }

    [Fact]
    public void A_policy_tells_the_period()
    {
        var notice = CustomerNotices.For(Policy(Owner))!;

        Assert.Equal(new NewMessage("policy", "Polica za Škoda Octavia je pripravljena",
            "Zavarovanje velja od 20. 11. 2026 do 19. 11. 2027. Polico POL-2026-0087 lahko prenesete v portalu."), notice.Message);
        Assert.Equal("polica-POL-2026-0087.pdf", ((PolicyIssued)notice.Live!.Content).Policy.FileName);
    }

    [Fact]
    public void Rejection_closure_and_expiry_end_the_application()
    {
        var rejected = CustomerNotices.For(Of("ApplicationRejected", Owner, """{"reason": "Vozilo ni vpisano v register vozil."}""", "ZAVRNJENA"))!;
        var closed = CustomerNotices.For(Of("ApplicationClosed", Owner, status: "ZAPRTA", vehicle: Octavia))!;
        var expired = CustomerNotices.For(Of("OfferExpired", Owner, status: "POTEKLA", vehicle: Octavia))!;

        Assert.Equal(new NewMessage("rejection", "Vloge za vaše vozilo ne moremo obravnavati", "Vozilo ni vpisano v register vozil."),
            rejected.Message);
        Assert.Equal("Vozilo ni vpisano v register vozil.", ((ApplicationRejected)rejected.Live!.Content).Reason);
        Assert.Equal((HubEvents.ApplicationClosed, "closed", "Vloga za Škoda Octavia je zaprta"), (closed.Live!.Name, closed.Message!.Kind, closed.Message.Subject));
        Assert.Equal((HubEvents.OfferExpired, "expired", "Ponudba za Škoda Octavia je potekla"), (expired.Live!.Name, expired.Message!.Kind, expired.Message.Subject));
    }

    [Theory]
    [InlineData("ApplicationSubmitted")]
    [InlineData("SupplementReceived")]
    [InlineData("OfferAccepted")]
    [InlineData("ReviewOverdue")]
    public void What_the_customer_did_itself_or_does_not_see_is_not_reported(string type) =>
        Assert.Null(CustomerNotices.For(Of(type, Owner, progress: "spis", text: "Vloga oddana (1 dokument)")));

    [Fact]
    public void An_application_without_owner_has_no_one_to_tell() =>
        Assert.Null(CustomerNotices.For(Offer(owner: null)));

    [Fact]
    public void A_malformed_payload_is_not_guessed() =>
        Assert.Throws<JsonException>(() => CustomerNotices.For(Of("OfferSent", Owner, """{"reviewed": false}""")));
}
