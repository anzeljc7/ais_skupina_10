using System.Collections.Concurrent;
using System.Net.Http.Headers;
using Insurance.Common.Process;
using Insurance.TestSupport;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Offers.Api.Integration;
using Offers.Tests;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(PostgresFixture))]

namespace Offers.Tests;

/// <summary>One PostgreSQL container (same image as docker compose) for the whole test run; tests isolate by unique ids.</summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18.7-alpine").Build();

    public string ConnectionString => _container.GetConnectionString();

    public async ValueTask InitializeAsync() => await _container.StartAsync();

    public async ValueTask DisposeAsync() => await _container.DisposeAsync();
}

/// <summary>Messages the service published to the process; can be made to fail like an unreachable Camunda.</summary>
public sealed class FakeProcess : IProcessMessages
{
    public ConcurrentQueue<(string Name, string CorrelationKey, string MessageId)> Published { get; } = new();

    public bool Unavailable { get; set; }

    public Task PublishAsync(string name, string correlationKey, string messageId, TimeSpan timeToLive, CancellationToken ct)
    {
        if (Unavailable)
        {
            throw new ProcessUnavailableException("test: Camunda is down");
        }

        Published.Enqueue((name, correlationKey, messageId));
        return Task.CompletedTask;
    }
}

/// <summary>Milestones the service reported to Applications.</summary>
public sealed class FakeApplications : IApplicationsMilestones
{
    public ConcurrentQueue<(Guid ApplicationId, string OfferNumber)> Accepted { get; } = new();

    public Task OfferAcceptedAsync(Guid applicationId, string offerNumber, CancellationToken ct)
    {
        Accepted.Enqueue((applicationId, offerNumber));
        return Task.CompletedTask;
    }
}

/// <summary>Offers against the test database, with the test key for customer tokens and fakes for Camunda and Applications.</summary>
public sealed class OffersApiFactory(PostgresFixture database) : WebApplicationFactory<Program>
{
    public FakeProcess Process { get; } = new();

    public FakeApplications Applications { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Offers", database.ConnectionString);
        builder.UseSetting("Auth:Issuer", TestTokens.Issuer);
        builder.ConfigureTestServices(services =>
        {
            services.UseTestKey();
            services.AddSingleton<IProcessMessages>(Process);
            services.AddSingleton<IApplicationsMilestones>(Applications);
        });
    }

    /// <summary>A client that calls as the given customer (audience offers).</summary>
    public HttpClient CustomerClient(string customer)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Customer(customer, "offers"));
        return client;
    }
}

/// <summary>Premium records as Premium.Api returns them (V04 from the running service; V01 MTPL only).</summary>
public static class Premiums
{
    public static object V04(string mtpl = "225.50", string casco = "632.40", string total = "857.90") => new
    {
        mtpl,
        casco,
        total,
        breakdown = new
        {
            mtplBase = 410,
            premiumClass = 5,
            classFactor = 0.55m,
            youngDriver = false,
            youngDriverFactor = 1,
            casco = new { sumInsured = 18600, vehicleAge = 3, cascoRate = 0.034m, deductible = 1, deductibleFactor = 1.00m },
        },
        tariff = "tarifa-v1",
    };

    public static object V01() => new
    {
        mtpl = "154.00",
        casco = "0.00",
        total = "154.00",
        breakdown = new { mtplBase = 280, premiumClass = 8, classFactor = 0.55m, youngDriver = false, youngDriverFactor = 1, casco = (object?)null },
        tariff = "tarifa-v1",
    };

    public const string V04Justification =
        "Premija AO znaša 225,50 EUR in upošteva premijski razred 5 iz evidence škodnega dogajanja ter moč motorja 110 kW. " +
        "Kasko znaša 632,40 EUR za vrednost vozila 18.600 EUR, ki je ocenjena po katalogu, s franšizo 1 %. Skupaj 857,90 EUR.";

    public static object Request(Guid applicationId, string? owner, object? premium = null, string? justification = V04Justification) => new
    {
        applicationId,
        owner,
        premium = premium ?? V04(),
        justification,
        rulesVersion = "pravila-v1",
        customer = new { name = "Luka Horvat" },
        vehicle = new { make = "Škoda", model = "Octavia", registration = "LJ 14-TAD", powerKw = 110 },
        reviewed = false,
    };
}
