using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;

namespace Applications.Tests;

public sealed class RecordApiTests : IDisposable
{
    private const string Url = "/api/v1/applications";
    private readonly ApplicationsApiFactory _factory;
    private readonly HttpClient _client;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public RecordApiTests(PostgresFixture database)
    {
        _factory = new ApplicationsApiFactory(database);
        _client = _factory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    // V04 as the intake agent should extract it (test-cases/data/test_set.json)
    private static object Extraction(int km = 42000, string[]? missing = null) => new
    {
        applicationDate = "2026-11-16",
        customer = new { id = "S-1004", name = "Luka Horvat", birthDate = "1988-11-02", licenseDate = "2007-01-15" },
        vehicle = new { registration = "LJ 14-TAD", vin = "SIM00000000000004", make = "Škoda", model = "Octavia",
            firstRegistration = "2023-03-14", powerKw = 110, km },
        insurance = new { type = "AO+KASKO", deductible = 1 },
        certificate = new { premiumClass = 5, claims5Years = 0, foreign = false },
        missing = missing ?? [],
        confidence = 0.95,
    };

    private static object Assessment(string condition = "dobro") => new
    {
        readings = new { registration = "LJ 14-TAD", km = 42300 },
        damages = Array.Empty<object>(),
        condition,
        missingViews = Array.Empty<string>(),
        unusableViews = Array.Empty<string>(),
        value = 18600,
        photoRegistrationMatch = true,
        kmDeviation = 0.007,
        confidence = 0.9,
    };

    private async Task<string> NewApplication()
    {
        var response = await _client.SendAsync(TestFiles.Post(Url, TestFiles.Form([TestFiles.Text("vloga", "AO in kasko za Octavio")]),
            TestFiles.Key()), Ct);
        return (string)(await response.Content.ReadFromJsonAsync<JsonNode>(Ct))!["id"]!;
    }

    private async Task<JsonNode> Put(string path, object body, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var response = await _client.PutAsJsonAsync(path, body, Ct);
        Assert.Equal(expected, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonNode>(Ct))!;
    }

    private async Task<string[]> EventTypes(string id) =>
        (await _client.GetFromJsonAsync<JsonNode>($"{Url}/{id}/events", Ct))!["items"]!.AsArray().Select(e => (string)e!["type"]!).ToArray();

    [Fact]
    public async Task Extraction_is_stored_as_version_1_and_read_back()
    {
        var id = await NewApplication();

        var written = await Put($"{Url}/{id}/extraction", Extraction());
        var read = (await _client.GetFromJsonAsync<JsonNode>($"{Url}/{id}/extraction", Ct))!;
        var application = (await _client.GetFromJsonAsync<JsonNode>($"{Url}/{id}", Ct))!;

        Assert.Equal(1, (int)written["version"]!);
        Assert.True((bool)written["changed"]!);
        Assert.Equal("LJ 14-TAD", (string?)read["data"]!["vehicle"]!["registration"]);
        Assert.Equal("Škoda", (string?)read["data"]!["vehicle"]!["make"]);
        Assert.Equal(1, (int?)application["extractionVersion"]);
        Assert.Equal(["ApplicationSubmitted", "ExtractedDataRecorded"], await EventTypes(id));
    }

    [Fact]
    public async Task Same_extraction_again_keeps_the_version_and_adds_no_event()
    {
        var id = await NewApplication();
        await Put($"{Url}/{id}/extraction", Extraction());

        // same content, different whitespace and property order
        var json = """{"confidence":0.95,"missing":[],"applicationDate":"2026-11-16","customer":{"id":"S-1004","name":"Luka Horvat","birthDate":"1988-11-02","licenseDate":"2007-01-15"},"vehicle":{"registration":"LJ 14-TAD","vin":"SIM00000000000004","make":"Škoda","model":"Octavia","firstRegistration":"2023-03-14","powerKw":110,"km":42000},"insurance":{"type":"AO+KASKO","deductible":1},"certificate":{"premiumClass":5,"claims5Years":0,"foreign":false}}""";
        var response = await _client.PutAsync($"{Url}/{id}/extraction", new StringContent(json, Encoding.UTF8, "application/json"), Ct);
        var again = (await response.Content.ReadFromJsonAsync<JsonNode>(Ct))!;

        Assert.Equal(1, (int)again["version"]!);
        Assert.False((bool)again["changed"]!);
        Assert.Equal(["ApplicationSubmitted", "ExtractedDataRecorded"], await EventTypes(id));
    }

    [Fact]
    public async Task Changed_extraction_is_a_new_version_and_old_versions_stay_readable()
    {
        var id = await NewApplication();
        await Put($"{Url}/{id}/extraction", Extraction(missing: ["potrdilo"]));

        var second = await Put($"{Url}/{id}/extraction", Extraction(km: 43000));
        var first = (await _client.GetFromJsonAsync<JsonNode>($"{Url}/{id}/extraction?version=1", Ct))!;
        var events = (await _client.GetFromJsonAsync<JsonNode>($"{Url}/{id}/events", Ct))!["items"]!.AsArray();

        Assert.Equal(2, (int)second["version"]!);
        Assert.Equal(42000, (int)first["data"]!["vehicle"]!["km"]!);
        Assert.Equal("potrdilo", (string?)events[1]!["payload"]!["missing"]![0]);
        Assert.Equal(2, (int)events[2]!["payload"]!["version"]!);
    }

    [Fact]
    public async Task Extraction_with_invalid_values_is_rejected_with_all_errors()
    {
        var id = await NewApplication();
        var body = new
        {
            insurance = new { type = "KASKO" },
            certificate = new { premiumClass = 21 },
            vehicle = new { powerKw = 0 },
            confidence = 1.5,
        };

        var errors = (await Put($"{Url}/{id}/extraction", body, HttpStatusCode.BadRequest))["errors"]!;

        foreach (var field in new[] { "insurance.type", "certificate.premiumClass", "vehicle.powerKw", "confidence", "missing" })
        {
            Assert.NotNull(errors[field]);
        }
    }

    [Fact]
    public async Task Vehicle_assessment_is_versioned_like_the_extraction()
    {
        var id = await NewApplication();

        var first = await Put($"{Url}/{id}/vehicle-assessment", Assessment());
        var same = await Put($"{Url}/{id}/vehicle-assessment", Assessment());
        var changed = await Put($"{Url}/{id}/vehicle-assessment", Assessment("slabse"));
        var read = (await _client.GetFromJsonAsync<JsonNode>($"{Url}/{id}/vehicle-assessment", Ct))!;

        Assert.Equal((1, 1, 2), ((int)first["version"]!, (int)same["version"]!, (int)changed["version"]!));
        Assert.Equal("slabse", (string?)read["data"]!["condition"]);
        Assert.Equal(["ApplicationSubmitted", "VehicleAssessmentRecorded", "VehicleAssessmentRecorded"], await EventTypes(id));
    }

    [Fact]
    public async Task Vehicle_assessment_with_unknown_codes_is_rejected()
    {
        var id = await NewApplication();
        var body = new
        {
            condition = "kot nov",
            missingViews = new[] { "zgoraj" },
            damages = new[] { new { part = "odbijač" } },
            confidence = 0.9,
        };

        var errors = (await Put($"{Url}/{id}/vehicle-assessment", body, HttpStatusCode.BadRequest))["errors"]!;

        Assert.NotNull(errors["condition"]);
        Assert.NotNull(errors["missingViews"]);
        Assert.NotNull(errors["damages"]);
    }

    [Fact]
    public async Task Missing_record_and_unknown_application_are_404()
    {
        var id = await NewApplication();

        var noRecord = await _client.GetAsync($"{Url}/{id}/extraction", Ct);
        var noVersion = await _client.GetAsync($"{Url}/{id}/vehicle-assessment?version=3", Ct);
        var noApplication = await _client.PutAsJsonAsync($"{Url}/{Guid.NewGuid()}/extraction", Extraction(), Ct);

        Assert.Equal(HttpStatusCode.NotFound, noRecord.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, noVersion.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, noApplication.StatusCode);
        Assert.Equal("Application not found", (string?)(await noApplication.Content.ReadFromJsonAsync<JsonNode>(Ct))!["title"]);
    }

    [Fact]
    public async Task Writer_is_recorded_from_the_actor_header()
    {
        var id = await NewApplication();
        var request = new HttpRequestMessage(HttpMethod.Put, $"{Url}/{id}/extraction") { Content = JsonContent.Create(Extraction()) };
        request.Headers.Add("X-Actor", "agent-intake");
        await _client.SendAsync(request, Ct);

        var read = (await _client.GetFromJsonAsync<JsonNode>($"{Url}/{id}/extraction", Ct))!;

        Assert.Equal("agent-intake", (string?)read["actor"]);
    }
}
