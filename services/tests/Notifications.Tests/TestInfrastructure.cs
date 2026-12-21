using System.Net.Http.Headers;
using System.Text.Json;
using Insurance.Events;
using Insurance.TestSupport;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Notifications.Tests;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(PostgresFixture))]

namespace Notifications.Tests;

/// <summary>One PostgreSQL container (same image as docker compose) for the whole test run; tests isolate by unique customers.</summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18.7-alpine").Build();

    public string ConnectionString => _container.GetConnectionString();

    public async ValueTask InitializeAsync() => await _container.StartAsync();

    public async ValueTask DisposeAsync() => await _container.DisposeAsync();
}

/// <summary>Notifications against the test database, with the test key for customer tokens; Kafka only when given.</summary>
public sealed class NotificationsApiFactory(PostgresFixture database, string? kafka = null) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Notifications", database.ConnectionString);
        builder.UseSetting("Auth:Issuer", TestTokens.Issuer);
        if (kafka is not null)
        {
            builder.UseSetting("Kafka:BootstrapServers", kafka);
            builder.UseSetting("Kafka:GroupId", "notifications-test-" + Guid.NewGuid());
        }

        builder.ConfigureTestServices(services => services.UseTestKey());
    }

    /// <summary>A client that calls as the given customer (audience notifications).</summary>
    public HttpClient CustomerClient(string customer)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Customer(customer, "notifications"));
        return client;
    }
}

/// <summary>Application events as Applications publishes them (payloads as its milestone routes write them).</summary>
public static class TestEvents
{
    private static long _sequence;

    public static readonly EventVehicle Octavia = new("Škoda", "Octavia", "LJ 14-TAD");

    public static ApplicationEvent Of(string type, string? owner, string payloadJson = "{}", string status = "V_OBRAVNAVI",
        string? progress = null, string? text = null, EventVehicle? vehicle = null, Guid? applicationId = null, DateTimeOffset? at = null)
    {
        using var payload = JsonDocument.Parse(payloadJson);
        return new ApplicationEvent(Guid.NewGuid(), Interlocked.Increment(ref _sequence), applicationId ?? Guid.NewGuid(), "VL-2026-0001", owner,
            type, at ?? DateTimeOffset.UtcNow, "camunda", status, progress, text, vehicle, payload.RootElement.Clone());
    }

    public static ApplicationEvent Supplement(string? owner, string missingJson, string deadline = "2026-12-15T16:40:00+00:00",
        EventVehicle? vehicle = null) =>
        Of("SupplementRequested", owner, $$"""
            {"round": 1, "maxRounds": 3, "deadline": "{{deadline}}",
             "message": "Za izračun premije potrebujemo še potrdilo o škodnem dogajanju vaše dosedanje zavarovalnice.",
             "missing": {{missingJson}}, "requestedBy": "agent"}
            """, "CAKA_DOPOLNITEV", vehicle: vehicle);

    public const string Certificate =
        """[{"slot": "potrdilo_o_skodnem_dogajanju", "label": "Potrdilo o škodnem dogajanju", "reason": "ni priloženo"}]""";

    public static ApplicationEvent Offer(string? owner, string casco = "632.40", string total = "857.90", Guid? applicationId = null,
        DateTimeOffset? at = null) =>
        Of("OfferSent", owner, $$$"""
            {"offer": {"number": "PON-2026-0142", "mtpl": "225.50", "casco": "{{{casco}}}", "total": "{{{total}}}", "validUntil": "2027-01-01",
                       "tariff": "tarifa-v1", "rulesVersion": "pravila-v1",
                       "considered": ["premijski razred 5 iz evidence škodnega dogajanja", "moč motorja 110 kW"],
                       "justification": "Premija AO upošteva premijski razred 5.",
                       "vehicle": {"make": "Škoda", "model": "Octavia", "registration": "LJ 14-TAD"}},
             "reviewed": false}
            """, "PONUDBA", vehicle: Octavia, applicationId: applicationId, at: at);

    public static ApplicationEvent Policy(string? owner) =>
        Of("PolicyIssued", owner, """
            {"policy": {"number": "POL-2026-0087", "validFrom": "2026-11-20", "validTo": "2027-11-19", "fileName": "polica-POL-2026-0087.pdf"}}
            """, "SKLENJENO", vehicle: Octavia);
}
