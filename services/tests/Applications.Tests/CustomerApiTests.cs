using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Insurance.Common;
using Insurance.TestSupport;
using Npgsql;

namespace Applications.Tests;

/// <summary>The customer's routes (/api/v1/me/applications): token, ownership, cover, and the application as the customer sees it.</summary>
public sealed class CustomerApiTests : IDisposable
{
    private const string Url = "/api/v1/me/applications";
    private const string InternalUrl = "/api/v1/applications";
    private readonly ApplicationsApiFactory _factory;
    private readonly PostgresFixture _database;
    private readonly string _customer = TestTokens.NewCustomer();
    private readonly HttpClient _client;
    private readonly HttpClient _internal;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public CustomerApiTests(PostgresFixture database)
    {
        _database = database;
        _factory = new ApplicationsApiFactory(database);
        _client = _factory.CustomerClient(_customer);
        _internal = _factory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _internal.Dispose();
        _factory.Dispose();
    }

    private static readonly Dictionary<string, string> Casco = new() { ["insuranceType"] = "AO+KASKO", ["deductible"] = "1" };

    private static async Task<(HttpResponseMessage Response, JsonNode? Body)> Submit(HttpClient client, IEnumerable<TestFile> files,
        IReadOnlyDictionary<string, string>? fields = null, string? key = null)
    {
        var response = await client.SendAsync(TestFiles.Post(Url, TestFiles.Form(files, fields: fields ?? Casco), key ?? TestFiles.Key()), Ct);
        return (response, await response.Content.ReadFromJsonAsync<JsonNode>(Ct));
    }

    private async Task<string> SubmitV04(HttpClient? client = null)
    {
        var (response, body) = await Submit(client ?? _client, TestFiles.V04());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (string)body!["id"]!;
    }

    private async Task<JsonNode> Mine(string id) => (await _client.GetFromJsonAsync<JsonNode>($"{Url}/{id}", Ct))!;

    // --- token -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Without_a_token_the_customer_routes_are_401()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _internal.GetAsync(Url, Ct)).StatusCode);
        var (response, _) = await Submit(_internal, TestFiles.V04());
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    public static TheoryData<string> InvalidTokens => new()
    {
        "audience",
        "issuer",
        "expired",
        "forged",
    };

    [Theory]
    [MemberData(nameof(InvalidTokens))]
    public async Task An_invalid_token_is_401(string what)
    {
        var token = what switch
        {
            "audience" => TestTokens.Customer(_customer, "offers"),
            "issuer" => TestTokens.Customer(_customer, "applications", issuer: "http://evil.example/realms/ais10"),
            "expired" => TestTokens.Customer(_customer, "applications", lifetime: TimeSpan.FromMinutes(-5)),
            _ => TestTokens.Customer(_customer, "applications", forged: true),
        };
        using var request = new HttpRequestMessage(HttpMethod.Get, Url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        Assert.Equal(HttpStatusCode.Unauthorized, (await _internal.SendAsync(request, Ct)).StatusCode);
    }

    [Fact]
    public async Task A_token_without_the_role_stranka_is_403()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",
            TestTokens.Customer(_customer, "applications", roles: ["default-roles-ais10", "tehnik"]));

        Assert.Equal(HttpStatusCode.Forbidden, (await _internal.SendAsync(request, Ct)).StatusCode);
    }

    // --- submission ----------------------------------------------------------------------------------------------

    [Fact]
    public async Task Submission_creates_the_customers_application()
    {
        var (response, body) = await Submit(_client, TestFiles.V04());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal($"{Url}/{body!["id"]}", response.Headers.Location?.OriginalString);
        Assert.Matches(@"^VL-\d{4}-\d{4,}$", (string)body["reference"]!);
        Assert.Equal("AO+KASKO", (string?)body["insuranceType"]);
        Assert.Equal(1, (int?)body["deductible"]);
        Assert.Equal("ODDANA", (string?)body["status"]);
        Assert.Null(body["progress"]);
        Assert.False((bool)body["reviewed"]!);
        Assert.Equal("", (string?)body["vehicle"]!["make"]);
        Assert.Equal(8, body["documents"]!.AsArray().Count);
        Assert.All(body["documents"]!.AsArray(), d => Assert.Null(d!["contentUrl"]));
        Assert.Equal("text/plain", (string?)body["documents"]!.AsArray().Single(d => (string?)d!["kind"] == "vloga")!["mediaType"]);
        Assert.Equal(["Vloga oddana (8 dokumentov)"], body["history"]!.AsArray().Select(h => (string)h!["text"]!));
        foreach (var absent in new[] { "supplement", "offer", "policy", "rejection" })
        {
            Assert.False(body.AsObject().ContainsKey(absent), absent);
        }

        // the internal route shows the owner and the cover to the process
        var file = (await _internal.GetFromJsonAsync<JsonNode>($"{InternalUrl}/{body["id"]}", Ct))!;
        Assert.Equal(_customer, (string?)file["owner"]);
        Assert.Equal((string?)body["reference"], (string?)file["reference"]);
        Assert.Equal("AO+KASKO", (string?)file["insuranceType"]);
    }

    [Fact]
    public async Task Mtpl_has_no_deductible_even_if_one_is_sent()
    {
        var (response, body) = await Submit(_client, [TestFiles.Text("vloga", "Samo AO."), V04("prometno_dovoljenje")],
            new Dictionary<string, string> { ["insuranceType"] = "AO", ["deductible"] = "1" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("AO", (string?)body!["insuranceType"]);
        Assert.Null(body["deductible"]);
    }

    public static TheoryData<string, string?, string?, string> InvalidCovers => new()
    {
        { "no type", null, null, "insuranceType" },
        { "unknown type", "KASKO", "1", "insuranceType" },
        { "casco without deductible", "AO+KASKO", null, "deductible" },
        { "deductible out of range", "AO+KASKO", "5", "deductible" },
    };

    [Theory]
    [MemberData(nameof(InvalidCovers))]
    public async Task Submission_needs_a_valid_cover(string because, string? type, string? deductible, string field)
    {
        var fields = new Dictionary<string, string>();
        if (type is not null) fields["insuranceType"] = type;
        if (deductible is not null) fields["deductible"] = deductible;

        var (response, body) = await Submit(_client, [V04("prometno_dovoljenje")], fields);

        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, because);
        Assert.NotNull(body!["errors"]![field]);
    }

    [Fact]
    public async Task Submission_needs_the_registration_document()
    {
        var (response, body) = await Submit(_client, [TestFiles.Text("vloga", "Brez prometnega dovoljenja.")]);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotNull(body!["errors"]!["prometno_dovoljenje"]);
    }

    [Theory]
    [InlineData("externalReference", "V04")]
    [InlineData("customerNumber", "S-1001")]
    [InlineData("applicationDate", "2026-11-16")]
    public async Task The_fields_of_test_applications_are_not_for_customers(string field, string value)
    {
        var fields = new Dictionary<string, string>(Casco) { [field] = value };
        var (response, body) = await Submit(_client, [V04("prometno_dovoljenje")], fields);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotNull(body!["errors"]![field]);
    }

    [Fact]
    public async Task The_customer_number_comes_from_the_token_and_the_date_is_the_day_of_the_submission()
    {
        using var known = _factory.CustomerClient(_customer, customerNumber: "S-1004");
        var (_, body) = await Submit(known, TestFiles.V04());

        var file = (await _internal.GetFromJsonAsync<JsonNode>($"{InternalUrl}/{body!["id"]}", Ct))!;
        Assert.Equal("S-1004", (string?)file["customerNumber"]);
        Assert.Equal(SlovenianFormat.Day((DateTimeOffset)file["createdAt"]!).ToString("yyyy-MM-dd"), (string?)file["applicationDate"]);
        Assert.False(body.AsObject().ContainsKey("customerNumber")); // for the process, not for the portal
    }

    [Fact]
    public async Task A_new_customer_has_no_number_and_getting_one_does_not_change_the_submission()
    {
        var key = TestFiles.Key();
        var (first, body) = await Submit(_client, TestFiles.V04(), key: key);
        using var numbered = _factory.CustomerClient(_customer, customerNumber: "S-2001");
        var (again, same) = await Submit(numbered, TestFiles.V04(), key: key);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal((string?)body!["id"], (string?)same!["id"]);
        var file = (await _internal.GetFromJsonAsync<JsonNode>($"{InternalUrl}/{body["id"]}", Ct))!;
        Assert.Null(file["customerNumber"]);
    }

    [Fact]
    public async Task The_same_key_returns_the_application_only_to_the_same_customer()
    {
        var key = TestFiles.Key();
        var (first, body) = await Submit(_client, TestFiles.V04(), key: key);
        var (again, same) = await Submit(_client, TestFiles.V04(), key: key);
        using var other = _factory.CustomerClient(TestTokens.NewCustomer());
        var (stranger, _) = await Submit(other, TestFiles.V04(), key: key);
        var (changed, _) = await Submit(_client, TestFiles.V04(), new Dictionary<string, string> { ["insuranceType"] = "AO" }, key);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal((string?)body!["id"], (string?)same!["id"]);
        Assert.Equal(HttpStatusCode.Conflict, stranger.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
    }

    // --- ownership -----------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_customer_sees_only_own_applications_newest_first()
    {
        var older = await SubmitV04();
        var newer = await SubmitV04();
        using var other = _factory.CustomerClient(TestTokens.NewCustomer());
        var foreign = await SubmitV04(other);

        var items = (await _client.GetFromJsonAsync<JsonNode>(Url, Ct))!["items"]!.AsArray().Select(i => (string)i!["id"]!).ToList();

        Assert.Equal([newer, older], items);
        Assert.DoesNotContain(foreign, items);
    }

    [Fact]
    public async Task Another_customers_application_is_404_everywhere()
    {
        using var other = _factory.CustomerClient(TestTokens.NewCustomer());
        var foreign = await SubmitV04(other);
        var document = (string)(await other.GetFromJsonAsync<JsonNode>($"{Url}/{foreign}", Ct))!["documents"]![0]!["id"]!;

        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"{Url}/{foreign}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"{Url}/{foreign}/documents/{document}/content", Ct)).StatusCode);
        var supplement = await _client.SendAsync(TestFiles.Post($"{Url}/{foreign}/supplements",
            TestFiles.Form([TestFiles.Text("sporocilo", "tuja vloga")]), TestFiles.Key()), Ct);
        Assert.Equal(HttpStatusCode.NotFound, supplement.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"{Url}/{Guid.NewGuid()}", Ct)).StatusCode);
    }

    [Fact]
    public async Task The_customer_downloads_a_document_as_uploaded()
    {
        var id = await SubmitV04();
        var registration = (await Mine(id))["documents"]!.AsArray().Single(d => (string?)d!["kind"] == "prometno_dovoljenje")!;

        var response = await _client.GetAsync($"{Url}/{id}/documents/{registration["id"]}/content", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(V04("prometno_dovoljenje").Content, await response.Content.ReadAsByteArrayAsync(Ct));
        Assert.Equal((string?)registration["fileName"], response.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
    }

    // --- the application as the customer sees it -------------------------------------------------------------------

    [Fact]
    public async Task Processing_steps_and_the_vehicle_come_from_the_event_log_and_the_extracted_data()
    {
        var id = await SubmitV04();
        var caseFile = await _internal.PostAsJsonAsync($"{InternalUrl}/{id}/case-file", new { }, Ct);
        Assert.Equal(HttpStatusCode.OK, caseFile.StatusCode);
        var opened = await Mine(id);

        var extraction = await _internal.PutAsJsonAsync($"{InternalUrl}/{id}/extraction", Extraction(), Ct);
        Assert.Equal(HttpStatusCode.OK, extraction.StatusCode);
        var extracted = await Mine(id);

        Assert.Equal("V_OBRAVNAVI", (string?)opened["status"]);
        Assert.Equal("spis", (string?)opened["progress"]);
        Assert.Equal("", (string?)opened["vehicle"]!["make"]);
        Assert.Equal("podatki", (string?)extracted["progress"]);
        Assert.Equal("Škoda", (string?)extracted["vehicle"]!["make"]);
        Assert.Equal("Octavia", (string?)extracted["vehicle"]!["model"]);
        Assert.Equal("LJ 14-TAD", (string?)extracted["vehicle"]!["registration"]);
        Assert.Equal(["Vloga oddana (8 dokumentov)", "Obdelava se je začela", "Podatki iz dokumentov prebrani"],
            extracted["history"]!.AsArray().Select(h => (string)h!["text"]!));
    }

    private Task<HttpResponseMessage> Supplement(string id, string key) =>
        _client.SendAsync(TestFiles.Post($"{Url}/{id}/supplements", TestFiles.Form([V04("potrdilo_o_skodnem_dogajanju")]), key), Ct);

    [Fact]
    public async Task A_supplement_is_409_unless_one_was_requested()
    {
        var id = await SubmitV04();

        var response = await Supplement(id, TestFiles.Key());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Single((await Mine(id))["history"]!.AsArray());
    }

    [Fact]
    public async Task A_requested_supplement_continues_the_processing()
    {
        var id = await SubmitV04();
        Assert.Equal(HttpStatusCode.OK, (await _internal.PostAsJsonAsync($"{InternalUrl}/{id}/case-file", new { }, Ct)).StatusCode);
        // the process milestone that requests a supplement comes in phase 2; until then the test sets the status itself
        await using (var dataSource = NpgsqlDataSource.Create(_database.ConnectionString))
        await using (var wait = dataSource.CreateCommand("UPDATE applications SET status = 'CAKA_DOPOLNITEV' WHERE id = @id"))
        {
            wait.Parameters.AddWithValue("id", Guid.Parse(id));
            await wait.ExecuteNonQueryAsync(Ct);
        }

        var key = TestFiles.Key();
        var first = await Supplement(id, key);
        var again = await Supplement(id, key);
        var application = await Mine(id);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal("V_OBRAVNAVI", (string?)application["status"]);
        Assert.Equal("spis", (string?)application["progress"]);
        Assert.Equal(["Vloga oddana (8 dokumentov)", "Obdelava se je začela", "Dopolnitev poslana"],
            application["history"]!.AsArray().Select(h => (string)h!["text"]!));
        Assert.Equal(1, application["documents"]!.AsArray().Count(d => (int)d!["round"]! == 1));
        Assert.Equal(HttpStatusCode.Conflict, (await Supplement(id, TestFiles.Key())).StatusCode);
    }

    // V04 as the intake agent extracts it (test-cases/data/test_set.json)
    private static object Extraction() => new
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

    private static TestFile V04(string slot) => TestFiles.V04().Single(f => f.Slot == slot);
}
