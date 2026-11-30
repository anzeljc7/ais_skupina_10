using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Registries.Tests;

public class RegistriesApiTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client = factory.CreateClient();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static object V01Verification => new
    {
        applicationDate = "2026-11-16",
        customer = new { id = "S-1001" },
        vehicle = new { registration = "LJ 11-TAA", vin = "SIM00000000000001", powerKw = 55, firstRegistration = "2019-06-10" },
        certificate = new { premiumClass = 8, claims5Years = 0, foreign = false },
    };

    [Theory]
    [InlineData("LJ 11-TAA")]
    [InlineData("lj 11-taa")]
    public async Task Vehicle_is_found_by_registration(string registration)
    {
        var vehicle = await _client.GetFromJsonAsync<JsonNode>($"/api/v1/vehicles/{Uri.EscapeDataString(registration)}", Ct);

        Assert.Equal(("LJ 11-TAA", "Renault", "Clio", "2019-06-10", 55),
            ((string?)vehicle!["registration"], (string?)vehicle["make"], (string?)vehicle["model"],
                (string?)vehicle["firstRegistration"], (int)vehicle["powerKw"]!));
    }

    [Fact]
    public async Task Unknown_vehicle_returns_problem_details_404()
    {
        var response = await _client.GetAsync("/api/v1/vehicles/XX%2000-000", Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Vehicles_are_searched_by_vin()
    {
        var found = await _client.GetFromJsonAsync<JsonArray>("/api/v1/vehicles?vin=SIM00000000000001", Ct);
        var none = await _client.GetFromJsonAsync<JsonArray>("/api/v1/vehicles?vin=UNKNOWN", Ct);
        var missing = await _client.GetAsync("/api/v1/vehicles", Ct);

        Assert.Equal("LJ 11-TAA", (string?)Assert.Single(found!)!["registration"]);
        Assert.Empty(none!);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
    }

    [Fact]
    public async Task Claims_history_requires_the_as_of_date()
    {
        var ok = await _client.GetFromJsonAsync<JsonNode>("/api/v1/customers/S-1023/claims-history?asOf=2026-11-16", Ct);
        var missing = await _client.GetAsync("/api/v1/customers/S-1023/claims-history", Ct);

        Assert.Equal((true, 18, 3, 3), ((bool)ok!["exists"]!, (int)ok["premiumClass"]!, (int)ok["claims3Years"]!, (int)ok["claims5Years"]!));
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
    }

    [Fact]
    public async Task Value_estimate_returns_value_and_breakdown()
    {
        var request = new { make = "Škoda", model = "Octavia", firstRegistration = "2023-03-14", km = 42300, condition = "dobro", asOf = "2026-11-16" };

        var response = await _client.PostAsJsonAsync("/api/v1/value-estimates", request, Ct);

        var body = (await response.Content.ReadFromJsonAsync<JsonNode>(Ct))!;
        Assert.Equal(18600, (int)body["value"]!);
        Assert.Equal(0.58m, (decimal)body["breakdown"]!["ageFactor"]!);
    }

    [Fact]
    public async Task Value_estimate_for_a_model_outside_the_catalog_returns_404()
    {
        var request = new { make = "Lada", model = "Niva", firstRegistration = "2020-01-01", km = 1000, condition = "dobro", asOf = "2026-11-16" };

        var response = await _client.PostAsJsonAsync("/api/v1/value-estimates", request, Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Value_estimate_with_invalid_condition_or_negative_km_returns_400()
    {
        var request = new { make = "VW", model = "Golf", firstRegistration = "2020-01-01", km = -1, condition = "kot nov", asOf = "2026-11-16" };

        var response = await _client.PostAsJsonAsync("/api/v1/value-estimates", request, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await response.Content.ReadFromJsonAsync<JsonNode>(Ct))!["errors"]!.AsObject();
        Assert.True(errors.ContainsKey("km") && errors.ContainsKey("condition"));
    }

    [Fact]
    public async Task Verification_returns_facts_and_no_mismatches_for_a_clean_application()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/verifications", V01Verification, Ct);

        var body = (await response.Content.ReadFromJsonAsync<JsonNode>(Ct))!;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True((bool)body["vehicleInRegister"]!);
        Assert.Empty(body["mismatches"]!.AsArray());
    }

    [Fact]
    public async Task Verification_with_missing_fields_returns_400()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/verifications", new { customer = new { id = "S-1001" } }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Simulated_unavailable_register_returns_503()
    {
        using var failing = factory.WithWebHostBuilder(b => b.UseSetting("Simulation:UnavailableRegistrations:0", "LJ 11-TAA"));
        using var client = failing.CreateClient();

        var verification = await client.PostAsJsonAsync("/api/v1/verifications", V01Verification, Ct);
        var lookup = await client.GetAsync("/api/v1/vehicles/LJ%2011-TAA", Ct);
        var other = await client.GetAsync("/api/v1/vehicles/LJ%2012-TAB", Ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, verification.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, lookup.StatusCode);
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
    }

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task Health_endpoints_are_healthy(string path)
    {
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync(path, Ct)).StatusCode);
    }

    [Fact]
    public async Task OpenApi_document_describes_all_endpoints()
    {
        var document = await _client.GetStringAsync("/openapi/v1.json", Ct);

        foreach (var path in new[] { "/api/v1/vehicles/{registration}", "/api/v1/customers/{customerId}/claims-history",
                     "/api/v1/value-estimates", "/api/v1/verifications" })
        {
            Assert.Contains(path, document, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task OpenApi_document_has_title_and_description()
    {
        var document = (await _client.GetFromJsonAsync<JsonNode>("/openapi/v1.json", Ct))!;

        Assert.Equal("Registries API", (string?)document["info"]!["title"]);
        Assert.False(string.IsNullOrWhiteSpace((string?)document["info"]!["description"]));
    }

    [Fact]
    public async Task Api_reference_page_is_served()
    {
        var response = await _client.GetAsync("/scalar/v1", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("Registries API", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Root_redirects_to_api_reference()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.GetAsync("/", Ct);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/scalar/v1", response.Headers.Location?.OriginalString);
    }
}
