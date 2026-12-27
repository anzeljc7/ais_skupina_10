using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace Applications.Tests;

public sealed class ApplicationApiTests : IDisposable
{
    private const string Url = "/api/v1/applications";
    private readonly ApplicationsApiFactory _factory;
    private readonly HttpClient _client;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ApplicationApiTests(PostgresFixture database)
    {
        _factory = new ApplicationsApiFactory(database);
        _client = _factory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private async Task<(HttpResponseMessage Response, JsonNode Body)> Submit(IEnumerable<TestFile> files, string? key,
        string? externalReference = null)
    {
        var response = await _client.SendAsync(TestFiles.Post(Url, TestFiles.Form(files, externalReference), key), Ct);
        return (response, (await response.Content.ReadFromJsonAsync<JsonNode>(Ct))!);
    }

    private async Task<string> SubmitV04()
    {
        var (response, body) = await Submit(TestFiles.V04(), TestFiles.Key());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (string)body["id"]!;
    }

    private async Task<JsonArray> Events(string id, long? after = null) =>
        (await _client.GetFromJsonAsync<JsonNode>($"{Url}/{id}/events" + (after is null ? "" : $"?after={after}"), Ct))!["items"]!.AsArray();

    [Fact]
    public async Task Submission_creates_the_application_with_all_documents()
    {
        var files = TestFiles.V04();
        var (response, body) = await Submit(files, TestFiles.Key(), externalReference: "V04");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal($"{Url}/{body["id"]}", response.Headers.Location?.OriginalString);
        Assert.Equal("ODDANA", (string?)body["status"]);
        Assert.Equal("V04", (string?)body["externalReference"]);
        Assert.Null(body["caseFileCreatedAt"]);
        var documents = body["documents"]!.AsArray();
        Assert.Equal(files.Count, documents.Count);
        Assert.All(documents, d => Assert.Equal(0, (int)d!["round"]!));
        Assert.Equal(5, documents.Count(d => (string?)d!["kind"] == "fotografija"));
        Assert.Equal(["desno", "levo", "spredaj", "stevec", "zadaj"],
            documents.Where(d => (string?)d!["kind"] == "fotografija").Select(d => (string)d!["view"]!).Order());
        Assert.Single(documents, d => (string?)d!["kind"] == "prometno_dovoljenje" && d["view"] is null);
    }

    [Fact]
    public async Task Document_content_is_returned_byte_for_byte_with_its_hash()
    {
        var photo = TestFiles.V04().Single(f => f.Slot == "foto_spredaj");
        var (_, body) = await Submit([photo], TestFiles.Key());
        var document = body["documents"]![0]!;

        var response = await _client.GetAsync((string)document["contentUrl"]!, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/jpeg", response.Content.Headers.ContentType?.MediaType);
        var content = await response.Content.ReadAsByteArrayAsync(Ct);
        Assert.Equal(photo.Content, content);
        var sha = Convert.ToHexStringLower(SHA256.HashData(content));
        Assert.Equal(sha, (string?)document["sha256"]);
        Assert.Equal($"\"{sha}\"", response.Headers.ETag?.Tag);
    }

    [Fact]
    public async Task Same_submission_twice_returns_the_same_application_without_a_second_event()
    {
        var key = TestFiles.Key();
        var (first, firstBody) = await Submit(TestFiles.V04(), key);
        var (second, secondBody) = await Submit(TestFiles.V04(), key);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal((string?)firstBody["id"], (string?)secondBody["id"]);
        Assert.Single(await Events((string)firstBody["id"]!));
    }

    [Fact]
    public async Task Same_idempotency_key_with_other_content_is_a_conflict()
    {
        var key = TestFiles.Key();
        await Submit([TestFiles.Text("vloga", "prva vsebina")], key);

        var (response, body) = await Submit([TestFiles.Text("vloga", "druga vsebina")], key);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("Idempotency key reused", (string?)body["title"]);
    }

    [Fact]
    public async Task Text_of_the_application_can_be_sent_as_a_form_field()
    {
        var form = new MultipartFormDataContent { { new StringContent("Prosim za ponudbo AO."), "vloga" } };

        var response = await _client.SendAsync(TestFiles.Post(Url, form, TestFiles.Key()), Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var document = (await response.Content.ReadFromJsonAsync<JsonNode>(Ct))!["documents"]![0]!;
        Assert.Equal("vloga", (string?)document["kind"]);
        Assert.Equal("text/plain; charset=utf-8", (string?)document["mediaType"]);
    }

    [Fact]
    public async Task Submission_without_idempotency_key_is_rejected()
    {
        var (response, body) = await Submit(TestFiles.V04(), key: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotNull(body["errors"]!["Idempotency-Key"]);
    }

    [Fact]
    public async Task Submission_that_is_not_multipart_is_rejected()
    {
        var request = new HttpRequestMessage(HttpMethod.Post, Url) { Content = JsonContent.Create(new { vloga = "x" }) };
        request.Headers.Add("Idempotency-Key", TestFiles.Key());

        var response = await _client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Unknown_slot_and_wrong_media_type_are_reported_together()
    {
        var (response, body) = await Submit(
            [new TestFile("racun", "racun.pdf", "application/pdf", [1, 2, 3]), new TestFile("foto_spredaj", "a.gif", "image/gif", [1])],
            TestFiles.Key());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotNull(body["errors"]!["racun"]);
        Assert.NotNull(body["errors"]!["foto_spredaj"]);
    }

    [Fact]
    public async Task Unknown_application_is_404_problem_details()
    {
        var response = await _client.GetAsync($"{Url}/{Guid.NewGuid()}", Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Applications_can_be_listed_by_external_reference()
    {
        var reference = $"T-{Guid.NewGuid():N}";
        await Submit([TestFiles.Text("vloga", "a")], TestFiles.Key(), reference);
        await Submit([TestFiles.Text("vloga", "b")], TestFiles.Key(), reference);

        var body = await _client.GetFromJsonAsync<JsonNode>($"{Url}?externalReference={reference}", Ct);

        Assert.Equal(2, body!["items"]!.AsArray().Count);
    }

    private async Task<(HttpResponseMessage Response, JsonNode Body)> SubmitWith(string? key, params (string Name, string Value)[] fields)
    {
        var form = TestFiles.Form([TestFiles.Text("vloga", "Prosim za ponudbo AO.")], fields: fields.ToDictionary(f => f.Name, f => f.Value));
        var response = await _client.SendAsync(TestFiles.Post(Url, form, key ?? TestFiles.Key()), Ct);
        return (response, (await response.Content.ReadFromJsonAsync<JsonNode>(Ct))!);
    }

    [Fact]
    public async Task A_test_application_states_its_customer_number_and_date()
    {
        var key = TestFiles.Key();
        var (created, body) = await SubmitWith(key, ("customerNumber", "S-1001"), ("applicationDate", "2026-11-16"));
        var (again, _) = await SubmitWith(key, ("customerNumber", "S-1001"), ("applicationDate", "2026-11-16"));
        var (other, _) = await SubmitWith(key, ("customerNumber", "S-1002"), ("applicationDate", "2026-11-16"));

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal("S-1001", (string?)body["customerNumber"]);
        Assert.Equal("2026-11-16", (string?)body["applicationDate"]);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, other.StatusCode);
        // the process reads both when it opens the case file
        var file = await (await _client.PostAsync($"{Url}/{body["id"]}/case-file", null, Ct)).Content.ReadFromJsonAsync<JsonNode>(Ct);
        Assert.Equal("S-1001", (string?)file!["customerNumber"]);
        Assert.Equal("2026-11-16", (string?)file["applicationDate"]);
    }

    [Theory]
    [InlineData("customerNumber", " ")]
    [InlineData("applicationDate", "16. 11. 2026")]
    [InlineData("applicationDate", "2026-02-30")]
    public async Task An_invalid_field_of_a_test_application_is_a_validation_error(string field, string value)
    {
        var (response, body) = await SubmitWith(null, (field, value));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotNull(body["errors"]![field]);
    }

    private async Task RequestSupplement(string id, int round) =>
        Assert.Equal(HttpStatusCode.OK, (await _client.PostAsJsonAsync($"{Url}/{id}/supplement-request",
            new { round, missing = new[] { "potrdilo" } }, Ct)).StatusCode);

    [Fact]
    public async Task Supplements_get_the_next_rounds_and_are_idempotent()
    {
        var id = await SubmitV04();
        await _client.PostAsync($"{Url}/{id}/case-file", null, Ct);
        var key = TestFiles.Key();
        var photo = TestFiles.V04().Single(f => f.Slot == "foto_zadaj");

        await RequestSupplement(id, 1);
        var first = await _client.SendAsync(TestFiles.Post($"{Url}/{id}/supplements", TestFiles.Form([photo]), key), Ct);
        var replay = await _client.SendAsync(TestFiles.Post($"{Url}/{id}/supplements", TestFiles.Form([photo]), key), Ct);
        await RequestSupplement(id, 2);
        var second = await _client.SendAsync(TestFiles.Post($"{Url}/{id}/supplements",
            TestFiles.Form([TestFiles.Text("sporocilo", "Pošiljam še potrdilo.")]), TestFiles.Key()), Ct);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        var documents = await _client.GetFromJsonAsync<JsonNode>($"{Url}/{id}/documents?round=2", Ct);
        Assert.Equal("sporocilo", (string?)documents!["items"]![0]!["kind"]);
        var received = (await Events(id)).Where(e => (string?)e!["type"] == "SupplementReceived").ToList();
        Assert.Equal([1, 2], received.Select(e => (int)e!["payload"]!["round"]!));
    }

    [Fact]
    public async Task A_supplement_without_a_request_is_409()
    {
        var id = await SubmitV04();
        await _client.PostAsync($"{Url}/{id}/case-file", null, Ct);

        var response = await _client.SendAsync(TestFiles.Post($"{Url}/{id}/supplements",
            TestFiles.Form([TestFiles.Text("sporocilo", "x")]), TestFiles.Key()), Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["ApplicationSubmitted", "CaseFileCreated"], (await Events(id)).Select(e => (string)e!["type"]!));
    }

    [Fact]
    public async Task Supplement_for_an_unknown_application_is_404()
    {
        var response = await _client.SendAsync(TestFiles.Post($"{Url}/{Guid.NewGuid()}/supplements",
            TestFiles.Form([TestFiles.Text("sporocilo", "x")]), TestFiles.Key()), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Case_file_is_opened_once()
    {
        var id = await SubmitV04();

        var first = await _client.PostAsync($"{Url}/{id}/case-file", null, Ct);
        var again = await _client.PostAsync($"{Url}/{id}/case-file", null, Ct);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        var body = (await again.Content.ReadFromJsonAsync<JsonNode>(Ct))!;
        Assert.Equal("V_OBRAVNAVI", (string?)body["status"]);
        Assert.NotNull(body["caseFileCreatedAt"]);
        var events = await Events(id);
        Assert.Equal(["ApplicationSubmitted", "CaseFileCreated"], events.Select(e => (string)e!["type"]!));
        Assert.Equal(8, (int)events[1]!["payload"]!["documentCount"]!);
    }

    [Fact]
    public async Task Case_file_of_an_unknown_application_is_404()
    {
        var response = await _client.PostAsync($"{Url}/{Guid.NewGuid()}/case-file", null, Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Events_are_ordered_with_versions_and_record_the_actor()
    {
        var id = await SubmitV04();
        var request = new HttpRequestMessage(HttpMethod.Post, $"{Url}/{id}/case-file");
        request.Headers.Add("X-Actor", "camunda");
        await _client.SendAsync(request, Ct);

        var events = await Events(id);
        var later = await Events(id, after: (long)events[0]!["sequence"]!);

        Assert.Equal([1, 2], events.Select(e => (int)e!["applicationVersion"]!));
        Assert.Equal(["anonymous", "camunda"], events.Select(e => (string)e!["actor"]!));
        Assert.Equal("CaseFileCreated", (string?)Assert.Single(later)!["type"]);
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
    public async Task OpenApi_document_describes_the_endpoints()
    {
        var document = (await _client.GetFromJsonAsync<JsonNode>("/openapi/v1.json", Ct))!;

        Assert.Equal("Applications API", (string?)document["info"]!["title"]);
        foreach (var path in new[] { Url, $"{Url}/{{id}}", $"{Url}/{{id}}/supplements", $"{Url}/{{id}}/case-file",
                     $"{Url}/{{id}}/documents", $"{Url}/{{id}}/documents/{{documentId}}/content", $"{Url}/{{id}}/events",
                     $"{Url}/{{id}}/extraction", $"{Url}/{{id}}/vehicle-assessment" })
        {
            Assert.NotNull(document["paths"]![path]);
        }
    }

    [Fact]
    public async Task Api_reference_page_is_served()
    {
        var response = await _client.GetAsync("/scalar/v1", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
