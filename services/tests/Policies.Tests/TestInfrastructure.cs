using System.Collections.Concurrent;
using System.Net.Http.Headers;
using Insurance.TestSupport;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Policies.Api.Contracts;
using Policies.Api.Integration;
using Policies.Tests;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(PostgresFixture))]

namespace Policies.Tests;

/// <summary>One PostgreSQL container (same image as docker compose) for the whole test run; tests isolate by unique ids.</summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18.7-alpine").Build();

    public string ConnectionString => _container.GetConnectionString();

    public async ValueTask InitializeAsync() => await _container.StartAsync();

    public async ValueTask DisposeAsync() => await _container.DisposeAsync();
}

/// <summary>Offers as the tests set them up; can be made unreachable.</summary>
public sealed class FakeOffers : IOffersClient
{
    public ConcurrentDictionary<string, AcceptedOffer> Offers { get; } = new();

    public bool Unavailable { get; set; }

    private int _reads;

    public int Reads => Volatile.Read(ref _reads);

    public Task<AcceptedOffer?> GetAsync(string number, CancellationToken ct)
    {
        Interlocked.Increment(ref _reads);
        if (Unavailable)
        {
            throw new OffersUnavailableException("test: Offers is down");
        }

        return Task.FromResult(Offers.TryGetValue(number, out var offer) ? offer : null);
    }

    /// <summary>An accepted V04 offer (AO and casco) of a new application.</summary>
    public AcceptedOffer Add(string? owner, string status = "SPREJETA")
    {
        var number = $"PON-2026-{Random.Shared.Next(100000, 999999)}";
        var offer = new AcceptedOffer(number, Guid.NewGuid(), owner, status, "AO+KASKO", 1, "225.50", "632.40", "857.90", "tarifa-v1",
            new VehicleInfo("Škoda", "Octavia", "LJ 14-TAD"), new PartyInfo("Luka Horvat"));
        Offers[number] = offer;
        return offer;
    }
}

/// <summary>Policies against the test database, with the test key for customer tokens and a fake Offers.</summary>
public sealed class PoliciesApiFactory(PostgresFixture database) : WebApplicationFactory<Program>
{
    public FakeOffers Offers { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Policies", database.ConnectionString);
        builder.UseSetting("Auth:Issuer", TestTokens.Issuer);
        builder.ConfigureTestServices(services =>
        {
            services.UseTestKey();
            services.AddSingleton<IOffersClient>(Offers);
        });
    }

    /// <summary>A client that calls as the given customer (audience policies).</summary>
    public HttpClient CustomerClient(string customer)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Customer(customer, "policies"));
        return client;
    }
}
