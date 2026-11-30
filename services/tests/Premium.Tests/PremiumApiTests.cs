using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Premium.Tests;

public class PremiumApiTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private const string Url = "/api/v1/premiums/calculate";
    private readonly HttpClient _client = factory.CreateClient();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static object ValidRequest(object? casco = null, int? premiumClass = 8) => new
    {
        calculationDate = "2026-11-16",
        driver = new { birthDate = "1981-02-03", licenseDate = "1999-05-20" },
        vehicle = new { powerKw = 55, firstRegistration = "2019-06-10" },
        premiumClass,
        casco,
    };

    [Fact]
    public async Task Valid_mtpl_request_returns_premium_with_breakdown_and_tariff_version()
    {
        var response = await _client.PostAsJsonAsync(Url, ValidRequest(), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<JsonNode>(Ct))!;
        Assert.Equal("154.00", (string?)body["mtpl"]);
        Assert.Equal("0.00", (string?)body["casco"]);
        Assert.Equal("154.00", (string?)body["total"]);
        Assert.Equal("tarifa-v1", (string?)body["tariff"]);
        Assert.Equal(0.7m, (decimal)body["breakdown"]!["classFactor"]!);
        Assert.Null(body["breakdown"]!["casco"]);
    }

    [Fact]
    public async Task Casco_request_returns_casco_part()
    {
        var response = await _client.PostAsJsonAsync(Url, ValidRequest(new { sumInsured = 15000, deductible = 1 }), Ct);

        var body = (await response.Content.ReadFromJsonAsync<JsonNode>(Ct))!;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(7, (int)body["breakdown"]!["casco"]!["vehicleAge"]!);
        Assert.Equal("630.00", (string?)body["casco"]); // 15,000 * 4.2 % (7 years)
    }

    [Fact]
    public async Task Missing_fields_return_validation_problem_listing_every_field()
    {
        var response = await _client.PostAsJsonAsync(Url, new { casco = new { } }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var errors = (await response.Content.ReadFromJsonAsync<JsonNode>(Ct))!["errors"]!.AsObject();
        Assert.Equivalent(new[]
        {
            "calculationDate", "driver.birthDate", "driver.licenseDate", "vehicle.powerKw",
            "casco.sumInsured", "casco.deductible", "vehicle.firstRegistration",
        }, errors.Select(e => e.Key).ToArray());
    }

    [Theory]
    [InlineData(0, null, "premiumClass")]
    [InlineData(21, null, "premiumClass")]
    [InlineData(8, 3, "casco.deductible")]
    public async Task Out_of_range_values_are_rejected(int premiumClass, int? deductible, string field)
    {
        var casco = deductible is null ? null : new { sumInsured = 15000, deductible };

        var response = await _client.PostAsJsonAsync(Url, ValidRequest(casco, premiumClass), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await response.Content.ReadFromJsonAsync<JsonNode>(Ct))!["errors"]!.AsObject();
        Assert.True(errors.ContainsKey(field));
    }

    [Fact]
    public async Task Dates_after_the_calculation_date_are_rejected()
    {
        var request = new
        {
            calculationDate = "2026-11-16",
            driver = new { birthDate = "1981-02-03", licenseDate = "2027-01-01" },
            vehicle = new { powerKw = 55 },
        };

        var response = await _client.PostAsJsonAsync(Url, request, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Malformed_json_returns_bad_request()
    {
        using var content = new StringContent("{ not json", Encoding.UTF8, "application/json");

        var response = await _client.PostAsync(Url, content, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task Health_endpoints_are_healthy(string path)
    {
        var response = await _client.GetAsync(path, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task OpenApi_document_describes_the_endpoint()
    {
        var document = await _client.GetStringAsync("/openapi/v1.json", Ct);

        Assert.Contains(Url, document, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenApi_document_has_title_and_description()
    {
        var document = (await _client.GetFromJsonAsync<JsonNode>("/openapi/v1.json", Ct))!;

        Assert.Equal("Premium API", (string?)document["info"]!["title"]);
        Assert.False(string.IsNullOrWhiteSpace((string?)document["info"]!["description"]));
    }

    [Fact]
    public async Task Api_reference_page_is_served()
    {
        var response = await _client.GetAsync("/scalar/v1", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("Premium API", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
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
