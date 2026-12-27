using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Applications.Api.Integration;
using Confluent.Kafka;
using Insurance.Events;
using Insurance.TestSupport;
using Microsoft.Extensions.DependencyInjection;

namespace Applications.Tests;

/// <summary>The outbox dispatcher to Kafka: every event once, in log order, with what Notifications needs.</summary>
public sealed class EventDispatcherTests : IDisposable
{
    private const string Url = "/api/v1/applications";
    private const string MeUrl = "/api/v1/me/applications";
    private readonly ApplicationsApiFactory _factory;
    private readonly HttpClient _internal;
    private readonly HttpClient _customer;
    private readonly string _owner = TestTokens.NewCustomer();
    private readonly EventDispatcher _dispatcher;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public EventDispatcherTests(PostgresFixture database)
    {
        _factory = new ApplicationsApiFactory(database);
        _internal = _factory.CreateClient();
        _internal.DefaultRequestHeaders.Add("X-Actor", "camunda");
        _customer = _factory.CustomerClient(_owner);
        _dispatcher = _factory.Services.GetRequiredService<EventDispatcher>();
    }

    public void Dispose()
    {
        _internal.Dispose();
        _customer.Dispose();
        _factory.Dispose();
    }

    private async Task<Guid> SubmitAsCustomer()
    {
        var response = await _customer.SendAsync(TestFiles.Post(MeUrl, TestFiles.Form(TestFiles.V04(),
            fields: new Dictionary<string, string> { ["insuranceType"] = "AO+KASKO", ["deductible"] = "1" }), TestFiles.Key()), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (Guid)(await response.Content.ReadFromJsonAsync<JsonNode>(Ct))!["id"]!;
    }

    private async Task Post(Guid id, string path, object body)
    {
        var response = await _internal.PostAsJsonAsync($"{Url}/{id}/{path}", body, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{path}: {response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
    }

    private async Task Put(Guid id, string path, object body)
    {
        var response = await _internal.PutAsJsonAsync($"{Url}/{id}/{path}", body, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{path}: {response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
    }

    /// <summary>Dispatches until nothing is pending (other tests leave their events pending too).</summary>
    private async Task Drain()
    {
        while (await _dispatcher.DispatchAsync(Ct) > 0)
        {
        }
    }

    private List<ApplicationEvent> EventsOf(Guid id) => _factory.Events.Published.Where(e => e.ApplicationId == id).ToList();

    private static readonly object Extraction = new
    {
        applicationDate = "2026-11-16",
        customer = new { id = "S-1004", name = "Luka Horvat", birthDate = "1988-11-02", licenseDate = "2007-01-15" },
        vehicle = new { registration = "LJ 14-TAD", vin = "SIM00000000000004", make = "Škoda", model = "Octavia",
            firstRegistration = "2023-03-14", powerKw = 110, km = 42000 },
        insurance = new { type = "AO+KASKO", deductible = 1 },
        certificate = new { premiumClass = 5, claims5Years = 0, foreign = false },
        missing = Array.Empty<string>(),
        confidence = 0.95,
    };

    [Fact]
    public async Task Each_event_is_published_once_in_order_with_the_customers_view()
    {
        var id = await SubmitAsCustomer();
        await Post(id, "case-file", new { });
        await Drain();
        await Put(id, "extraction", Extraction);
        await Post(id, "supplement-request", new { round = 1, missing = new[] { "potrdilo" } });
        await Post(id, "closure", new { });
        await Drain();
        await Drain();

        var events = EventsOf(id);
        Assert.Equal(["ApplicationSubmitted", "CaseFileCreated", "ExtractedDataRecorded", "SupplementRequested", "ApplicationClosed"],
            events.Select(e => e.Type));
        Assert.Equal(events.OrderBy(e => e.Sequence).Select(e => e.Id), events.Select(e => e.Id));
        Assert.All(events, e => Assert.Equal(_owner, e.Owner));
        Assert.All(events, e => Assert.Matches(@"^VL-\d{4}-\d{4,}$", e.Reference));
        Assert.Equal(["ODDANA", "V_OBRAVNAVI", "V_OBRAVNAVI", "CAKA_DOPOLNITEV", "ZAPRTA"], events.Select(e => e.Status));
        Assert.Equal([null, "spis", "podatki", null, null], events.Select(e => e.Progress));
        Assert.Equal("Vloga oddana (8 dokumentov)", events[0].Text);
        Assert.Equal("Podatki iz dokumentov prebrani", events[2].Text);
        Assert.Equal(["stranka", "camunda", "camunda", "camunda", "camunda"], events.Select(e => e.Actor));

        // the vehicle is known once extracted (here: at the time of the second dispatch)
        Assert.Null(events[0].Vehicle);
        Assert.Equal(new EventVehicle("Škoda", "Octavia", "LJ 14-TAD"), events[2].Vehicle);

        // the payload as written by Applications
        Assert.Equal(1, events[3].Payload.GetProperty("round").GetInt32());
        Assert.Equal("potrdilo_o_skodnem_dogajanju", events[3].Payload.GetProperty("missing")[0].GetProperty("slot").GetString());
        Assert.Equal("Vloga zaprta, ker dopolnitve nismo prejeli v roku", events[4].Text);
    }

    [Fact]
    public async Task An_application_without_owner_is_published_too()
    {
        var response = await _internal.SendAsync(TestFiles.Post(Url, TestFiles.Form([TestFiles.Text("vloga", "Prosim za zavarovanje.")]),
            TestFiles.Key()), Ct);
        var id = (Guid)(await response.Content.ReadFromJsonAsync<JsonNode>(Ct))!["id"]!;

        await Drain();

        var submitted = Assert.Single(EventsOf(id));
        Assert.Null(submitted.Owner);
        Assert.Equal("Vloga oddana (1 dokument)", submitted.Text);
    }

    [Fact]
    public async Task Nothing_is_marked_while_kafka_is_unavailable()
    {
        var id = await SubmitAsCustomer();
        _factory.Events.Unavailable = true;

        await Assert.ThrowsAsync<KafkaException>(() => _dispatcher.DispatchAsync(Ct));
        _factory.Events.Unavailable = false;
        await Drain();

        Assert.Single(EventsOf(id));
    }
}
