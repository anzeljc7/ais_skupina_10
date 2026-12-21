using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Insurance.TestSupport;
using Npgsql;
using UglyToad.PdfPig;

namespace Offers.Tests;

public sealed class OfferApiTests : IDisposable
{
    private const string Url = "/api/v1/offers";
    private readonly OffersApiFactory _factory;
    private readonly PostgresFixture _database;
    private readonly HttpClient _internal;
    private readonly string _customer = TestTokens.NewCustomer();
    private readonly HttpClient _client;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public OfferApiTests(PostgresFixture database)
    {
        _database = database;
        _factory = new OffersApiFactory(database);
        _internal = _factory.CreateClient();
        _client = _factory.CustomerClient(_customer);
    }

    public void Dispose()
    {
        _internal.Dispose();
        _client.Dispose();
        _factory.Dispose();
    }

    private async Task<(HttpResponseMessage Response, JsonNode? Body)> Create(object request)
    {
        var response = await _internal.PostAsJsonAsync(Url, request, Ct);
        return (response, await response.Content.ReadFromJsonAsync<JsonNode>(Ct));
    }

    /// <summary>A new offer of the customer's application; returns the application id and the offer number.</summary>
    private async Task<(Guid ApplicationId, string Number)> Offered(string? owner = null)
    {
        var applicationId = Guid.NewGuid();
        var (response, body) = await Create(Premiums.Request(applicationId, owner ?? _customer));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (applicationId, (string)body!["number"]!);
    }

    private Task<HttpResponseMessage> Accept(Guid applicationId, string number, bool? terms = true, HttpClient? client = null) =>
        (client ?? _client).PostAsJsonAsync($"/api/v1/me/applications/{applicationId}/offer/acceptance",
            new { offerNumber = number, termsAccepted = terms }, Ct);

    // --- composing and checking ----------------------------------------------------------------------------------

    [Fact]
    public async Task The_offer_is_composed_from_the_premium_record()
    {
        var applicationId = Guid.NewGuid();

        var (response, offer) = await Create(Premiums.Request(applicationId, _customer));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Matches(@"^PON-\d{4}-\d{4,}$", (string)offer!["number"]!);
        Assert.Equal($"{Url}/{offer["number"]}", response.Headers.Location?.OriginalString);
        Assert.Equal(applicationId.ToString(), (string?)offer["applicationId"]);
        Assert.Equal(_customer, (string?)offer["owner"]);
        Assert.Equal("PONUDBA", (string?)offer["status"]);
        Assert.Equal("AO+KASKO", (string?)offer["insuranceType"]);
        Assert.Equal(1, (int?)offer["deductible"]);
        Assert.Equal(("225.50", "632.40", "857.90"), ((string)offer["mtpl"]!, (string)offer["casco"]!, (string)offer["total"]!));
        Assert.Equal(DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30), DateOnly.Parse((string)offer["validUntil"]!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(("tarifa-v1", "pravila-v1"), ((string)offer["tariff"]!, (string)offer["rulesVersion"]!));
        Assert.Equal(["premijski razred 5 iz evidence škodnega dogajanja", "moč motorja 110 kW", "vozilo staro 3 leta",
            "vrednost vozila 18.600 EUR (zavarovalna vsota za kasko)", "franšiza 1 %"], offer["considered"]!.AsArray().Select(c => (string)c!));
        Assert.Equal(Premiums.V04Justification, (string?)offer["justification"]);
        Assert.Equal("agent", (string?)offer["justificationSource"]);
        Assert.Equal("Škoda", (string?)offer["vehicle"]!["make"]);
    }

    [Fact]
    public async Task A_repeated_call_returns_the_same_offer()
    {
        var applicationId = Guid.NewGuid();

        var (first, created) = await Create(Premiums.Request(applicationId, _customer));
        var (second, again) = await Create(Premiums.Request(applicationId, _customer, justification: "drugo besedilo"));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal((string?)created!["number"], (string?)again!["number"]);
        Assert.Equal(Premiums.V04Justification, (string?)again["justification"]);
    }

    [Fact]
    public async Task A_justification_with_an_amount_not_in_the_premium_gets_the_template()
    {
        var (_, offer) = await Create(Premiums.Request(Guid.NewGuid(), _customer,
            justification: "Premija AO znaša 199,00 EUR, kar je ugodno."));

        Assert.Equal("predloga", (string?)offer!["justificationSource"]);
        Assert.Equal("Premija za obvezno avtomobilsko zavarovanje (AO) znaša 225,50 EUR in upošteva premijski razred 5. Kasko znaša " +
                     "632,40 EUR za vrednost vozila 18.600 EUR s franšizo 1 %. Skupna letna premija je 857,90 EUR po tarifi tarifa-v1.",
            (string?)offer["justification"]);

        await using var dataSource = NpgsqlDataSource.Create(_database.ConnectionString);
        await using var rejected = dataSource.CreateCommand("SELECT rejected_justification FROM offers WHERE number = @n");
        rejected.Parameters.AddWithValue("n", (string)offer["number"]!);
        Assert.Equal("Premija AO znaša 199,00 EUR, kar je ugodno.", await rejected.ExecuteScalarAsync(Ct));
    }

    [Fact]
    public async Task Mtpl_only_has_no_casco_and_no_deductible()
    {
        var (_, offer) = await Create(Premiums.Request(Guid.NewGuid(), null, Premiums.V01(), justification: null));

        Assert.Equal("AO", (string?)offer!["insuranceType"]);
        Assert.Null(offer["deductible"]);
        Assert.Null(offer["owner"]);
        Assert.Equal("0.00", (string?)offer["casco"]);
        Assert.Equal("predloga", (string?)offer["justificationSource"]);
        Assert.DoesNotContain(offer["considered"]!.AsArray(), c => ((string)c!).Contains("franšiza", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_premium_that_does_not_add_up_is_422()
    {
        var (response, problem) = await Create(Premiums.Request(Guid.NewGuid(), _customer, Premiums.V04(total: "857.91")));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains("857.91", (string?)problem!["detail"]);
    }

    public static TheoryData<string, object, string> Invalid => new()
    {
        { "no application", new { premium = Premiums.V04(), rulesVersion = "v1" }, "applicationId" },
        { "no premium", new { applicationId = Guid.NewGuid(), rulesVersion = "v1" }, "premium" },
        { "amount format", new { applicationId = Guid.NewGuid(), premium = Premiums.V04(mtpl: "225.5"), rulesVersion = "v1" }, "premium.mtpl" },
        { "casco without breakdown", new { applicationId = Guid.NewGuid(), rulesVersion = "v1",
            premium = new { mtpl = "154.00", casco = "10.00", total = "164.00", tariff = "tarifa-v1",
                breakdown = new { mtplBase = 280, premiumClass = 8, classFactor = 0.55m, youngDriver = false, youngDriverFactor = 1 } } }, "premium.casco" },
        { "no rules version", new { applicationId = Guid.NewGuid(), premium = Premiums.V04() }, "rulesVersion" },
    };

    [Theory]
    [MemberData(nameof(Invalid))]
    public async Task Invalid_requests_are_400(string because, object request, string field)
    {
        var (response, problem) = await Create(request);

        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, because);
        Assert.NotNull(problem!["errors"]![field]);
    }

    [Fact]
    public async Task An_offer_is_read_by_its_number()
    {
        var (_, number) = await Offered();

        var offer = await _internal.GetFromJsonAsync<JsonNode>($"{Url}/{number}", Ct);

        Assert.Equal(number, (string?)offer!["number"]);
        Assert.Equal(HttpStatusCode.NotFound, (await _internal.GetAsync($"{Url}/PON-2000-0000", Ct)).StatusCode);
    }

    // --- acceptance ----------------------------------------------------------------------------------------------

    [Fact]
    public async Task Accepting_tells_the_process_and_applications_once()
    {
        var (applicationId, number) = await Offered();

        var first = await Accept(applicationId, number);
        var again = await Accept(applicationId, number);
        var offer = await _internal.GetFromJsonAsync<JsonNode>($"{Url}/{number}", Ct);

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
        Assert.Equal("SPREJETA", (string?)offer!["status"]);
        Assert.NotNull(offer["acceptedAt"]);
        var published = Assert.Single(_factory.Process.Published, p => p.CorrelationKey == applicationId.ToString());
        Assert.Equal(("offer-accepted", $"offer-accepted:{number}"), (published.Name, published.MessageId));
        // Applications hears it on every accepted call (best effort, idempotent there)
        Assert.Equal(2, _factory.Applications.Accepted.Count(a => a.ApplicationId == applicationId && a.OfferNumber == number));
    }

    [Fact]
    public async Task An_offer_without_owner_is_accepted_on_the_internal_route()
    {
        // applications submitted without a customer (process test) have offers without an owner
        var applicationId = Guid.NewGuid();
        var (_, created) = await Create(Premiums.Request(applicationId, owner: null));
        var number = (string)created!["number"]!;

        var accepted = await _internal.PostAsync($"{Url}/{number}/acceptance", null, Ct);
        var again = await _internal.PostAsync($"{Url}/{number}/acceptance", null, Ct);
        var unknown = await _internal.PostAsync($"{Url}/PON-2000-0000/acceptance", null, Ct);

        Assert.Equal((HttpStatusCode.NoContent, HttpStatusCode.NoContent), (accepted.StatusCode, again.StatusCode));
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal("SPREJETA", (string?)(await _internal.GetFromJsonAsync<JsonNode>($"{Url}/{number}", Ct))!["status"]);
        Assert.Single(_factory.Process.Published, p => p.CorrelationKey == applicationId.ToString());
        Assert.Contains(_factory.Applications.Accepted, a => a.ApplicationId == applicationId && a.OfferNumber == number);
    }

    [Fact]
    public async Task Without_accepted_terms_it_is_400()
    {
        var (applicationId, number) = await Offered();

        foreach (bool? terms in new bool?[] { false, null })
        {
            var response = await Accept(applicationId, number, terms);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        Assert.DoesNotContain(_factory.Process.Published, p => p.CorrelationKey == applicationId.ToString());
    }

    [Fact]
    public async Task Another_number_is_409_and_another_customers_offer_is_404()
    {
        var (applicationId, number) = await Offered();
        using var stranger = _factory.CustomerClient(TestTokens.NewCustomer());

        Assert.Equal(HttpStatusCode.Conflict, (await Accept(applicationId, "PON-2000-0000")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Accept(applicationId, number, client: stranger)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/v1/me/applications/{applicationId}/offer/document", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Accept(Guid.NewGuid(), number)).StatusCode);
    }

    [Fact]
    public async Task Without_a_token_it_is_401_and_with_another_audience_too()
    {
        var (applicationId, number) = await Offered();
        using var applicationsToken = _factory.CreateClient();
        applicationsToken.DefaultRequestHeaders.Authorization = new("Bearer", TestTokens.Customer(_customer, "applications"));

        Assert.Equal(HttpStatusCode.Unauthorized, (await Accept(applicationId, number, client: _internal)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Accept(applicationId, number, client: applicationsToken)).StatusCode);
    }

    [Fact]
    public async Task An_expired_offer_is_409()
    {
        var (applicationId, number) = await Offered();
        await using (var dataSource = NpgsqlDataSource.Create(_database.ConnectionString))
        await using (var expire = dataSource.CreateCommand("UPDATE offers SET valid_until = current_date - 1 WHERE number = @n"))
        {
            expire.Parameters.AddWithValue("n", number);
            await expire.ExecuteNonQueryAsync(Ct);
        }

        var response = await Accept(applicationId, number);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("expired", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task When_the_process_is_unreachable_nothing_changes_and_a_retry_works()
    {
        var (applicationId, number) = await Offered();
        _factory.Process.Unavailable = true;

        var down = await Accept(applicationId, number);
        var offer = await _internal.GetFromJsonAsync<JsonNode>($"{Url}/{number}", Ct);
        _factory.Process.Unavailable = false;
        var retry = await Accept(applicationId, number);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, down.StatusCode);
        Assert.Equal("PONUDBA", (string?)offer!["status"]);
        Assert.Equal(HttpStatusCode.NoContent, retry.StatusCode);
    }

    // --- document ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_customer_downloads_the_offer_as_pdf()
    {
        var (applicationId, number) = await Offered();

        var response = await _client.GetAsync($"/api/v1/me/applications/{applicationId}/offer/document", Ct);
        var bytes = await response.Content.ReadAsByteArrayAsync(Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal($"ponudba-{number}.pdf", response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName);
        using var pdf = PdfDocument.Open(bytes);
        var text = string.Join("\n", pdf.GetPages().Select(p => string.Join(" ", p.GetWords().Select(w => w.Text))));
        foreach (var expected in new[] { $"Ponudba {number}", "Zavarovalnica AIS", "Luka Horvat", "Škoda Octavia, LJ 14-TAD", "225,50 EUR",
                     "632,40 EUR", "857,90 EUR", "franšiza 1 %", "upoštevali", "škodnega dogajanja" })
        {
            Assert.Contains(expected, text, StringComparison.Ordinal);
        }
    }
}
