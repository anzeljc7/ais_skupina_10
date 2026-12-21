using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Insurance.TestSupport;
using Policies.Api.Data;
using UglyToad.PdfPig;

namespace Policies.Tests;

public sealed class PolicyApiTests : IDisposable
{
    private const string Url = "/api/v1/policies";
    private readonly PoliciesApiFactory _factory;
    private readonly HttpClient _internal;
    private readonly string _customer = TestTokens.NewCustomer();
    private readonly HttpClient _client;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public PolicyApiTests(PostgresFixture database)
    {
        _factory = new PoliciesApiFactory(database);
        _internal = _factory.CreateClient();
        _client = _factory.CustomerClient(_customer);
    }

    public void Dispose()
    {
        _internal.Dispose();
        _client.Dispose();
        _factory.Dispose();
    }

    private async Task<(HttpResponseMessage Response, JsonNode? Body)> Issue(Guid applicationId, string offerNumber)
    {
        var response = await _internal.PostAsJsonAsync(Url, new { applicationId, offerNumber }, Ct);
        return (response, await response.Content.ReadFromJsonAsync<JsonNode>(Ct));
    }

    [Fact]
    public async Task The_policy_is_issued_for_the_accepted_offer()
    {
        var offer = _factory.Offers.Add(_customer);

        var (response, policy) = await Issue(offer.ApplicationId, offer.Number);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var number = (string)policy!["number"]!;
        Assert.Matches(@"^POL-\d{4}-\d{4,}$", number);
        Assert.Equal($"{Url}/{number}", response.Headers.Location?.OriginalString);
        Assert.Equal($"polica-{number}.pdf", (string?)policy["fileName"]);
        Assert.Equal(offer.Number, (string?)policy["offerNumber"]);
        Assert.Equal(_customer, (string?)policy["owner"]);
        var from = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1);
        Assert.Equal(from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), (string?)policy["validFrom"]);
        Assert.Equal(from.AddDays(-1).AddYears(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), (string?)policy["validTo"]);
        Assert.Equal(("AO+KASKO", 1, "857.90"), ((string)policy["insuranceType"]!, (int)policy["deductible"]!, (string)policy["total"]!));
        Assert.Equal(number, (string?)(await _internal.GetFromJsonAsync<JsonNode>($"{Url}/{number}", Ct))!["number"]);
    }

    [Fact]
    public async Task A_repeated_step_returns_the_policy_without_asking_offers()
    {
        var offer = _factory.Offers.Add(_customer);
        var (_, first) = await Issue(offer.ApplicationId, offer.Number);
        var reads = _factory.Offers.Reads;
        _factory.Offers.Unavailable = true;

        var (response, again) = await Issue(offer.ApplicationId, offer.Number);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal((string?)first!["number"], (string?)again!["number"]);
        Assert.Equal(reads, _factory.Offers.Reads);
    }

    [Fact]
    public async Task An_offer_that_is_not_accepted_or_not_of_the_application_is_409()
    {
        var open = _factory.Offers.Add(_customer, status: "PONUDBA");
        var other = _factory.Offers.Add(_customer);

        var (notAccepted, problem) = await Issue(open.ApplicationId, open.Number);
        var (foreign, _) = await Issue(Guid.NewGuid(), other.Number);

        Assert.Equal(HttpStatusCode.Conflict, notAccepted.StatusCode);
        Assert.Contains("PONUDBA", (string?)problem!["detail"]);
        Assert.Equal(HttpStatusCode.Conflict, foreign.StatusCode);
    }

    [Fact]
    public async Task A_second_offer_for_an_issued_application_is_409()
    {
        var offer = _factory.Offers.Add(_customer);
        await Issue(offer.ApplicationId, offer.Number);

        var (response, _) = await Issue(offer.ApplicationId, "PON-2026-0000");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task An_unknown_offer_is_422_and_unreachable_offers_503()
    {
        var (unknown, _) = await Issue(Guid.NewGuid(), "PON-2026-0000");
        var offer = _factory.Offers.Add(_customer);
        _factory.Offers.Unavailable = true;
        var (down, _) = await Issue(offer.ApplicationId, offer.Number);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, down.StatusCode);
    }

    [Fact]
    public async Task A_request_without_application_or_offer_is_400()
    {
        var response = await _internal.PostAsJsonAsync(Url, new { }, Ct);
        var problem = await response.Content.ReadFromJsonAsync<JsonNode>(Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotNull(problem!["errors"]!["applicationId"]);
        Assert.NotNull(problem["errors"]!["offerNumber"]);
    }

    [Fact]
    public async Task The_customer_downloads_the_policy_as_pdf_and_nobody_else()
    {
        var offer = _factory.Offers.Add(_customer);
        var (_, policy) = await Issue(offer.ApplicationId, offer.Number);
        var number = (string)policy!["number"]!;
        var url = $"/api/v1/me/applications/{offer.ApplicationId}/policy/document";
        using var stranger = _factory.CustomerClient(TestTokens.NewCustomer());

        var response = await _client.GetAsync(url, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal($"polica-{number}.pdf", response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName);
        using var pdf = PdfDocument.Open(await response.Content.ReadAsByteArrayAsync(Ct));
        var text = string.Join("\n", pdf.GetPages().Select(p => string.Join(" ", p.GetWords().Select(w => w.Text))));
        var from = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1);
        foreach (var expected in new[] { $"Zavarovalna polica {number}", offer.Number, "Luka Horvat", "Škoda Octavia, LJ 14-TAD", "857,90 EUR",
                     $"{from.Day}. {from.Month}. {from.Year}", "franšiza 1 %" })
        {
            Assert.Contains(expected, text, StringComparison.Ordinal);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(url, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _internal.GetAsync(url, Ct)).StatusCode);
    }

    [Theory]
    [InlineData("2026-12-21T10:00:00Z", "2026-12-22", "2027-12-21")]
    [InlineData("2028-02-28T23:30:00Z", "2028-02-29", "2029-02-28")]
    [InlineData("2028-02-29T08:00:00Z", "2028-03-01", "2029-02-28")]
    public void The_policy_runs_one_year_from_the_next_day(string issued, string from, string to)
    {
        var (validFrom, validTo) = PolicyStore.Period(DateTimeOffset.Parse(issued, CultureInfo.InvariantCulture));

        Assert.Equal((DateOnly.Parse(from, CultureInfo.InvariantCulture), DateOnly.Parse(to, CultureInfo.InvariantCulture)), (validFrom, validTo));
    }
}
