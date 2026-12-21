using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Applications.Api.Domain;
using Insurance.TestSupport;
using Npgsql;

namespace Applications.Tests;

/// <summary>Milestones of the process (internal routes) and how the customer sees them (/api/v1/me).</summary>
public sealed class MilestoneApiTests : IDisposable
{
    private const string Url = "/api/v1/applications";
    private const string MeUrl = "/api/v1/me/applications";
    private readonly ApplicationsApiFactory _factory;
    private readonly PostgresFixture _database;
    private readonly HttpClient _internal;
    private readonly HttpClient _customer;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public MilestoneApiTests(PostgresFixture database)
    {
        _database = database;
        _factory = new ApplicationsApiFactory(database);
        _internal = _factory.CreateClient();
        _internal.DefaultRequestHeaders.Add("X-Actor", "camunda");
        _customer = _factory.CustomerClient(TestTokens.NewCustomer());
    }

    public void Dispose()
    {
        _internal.Dispose();
        _customer.Dispose();
        _factory.Dispose();
    }

    private static object Offer(string number = "PON-2026-0001", bool reviewed = false, object? vehicle = null) => new
    {
        number,
        mtpl = "412.50",
        casco = "632.40",
        total = "1044.90",
        validUntil = "2027-01-20",
        tariff = "tarifa-v1",
        rulesVersion = "pravila-v1",
        considered = new[] { "premijski razred 5", "kasko s 1 % franšize" },
        justification = "Premija za AO znaša 412,50 EUR, za kasko 632,40 EUR.",
        vehicle,
        reviewed,
    };

    private static readonly object Policy = new { number = "POL-2026-0001", validFrom = "2026-12-22", validTo = "2027-12-21", fileName = "polica-POL-2026-0001.pdf" };

    /// <summary>A customer's application with its case file opened (V_OBRAVNAVI).</summary>
    private async Task<string> InProgress()
    {
        var response = await _customer.SendAsync(TestFiles.Post(MeUrl, TestFiles.Form(TestFiles.V04(),
            fields: new Dictionary<string, string> { ["insuranceType"] = "AO+KASKO", ["deductible"] = "1" }), TestFiles.Key()), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var id = (string)(await response.Content.ReadFromJsonAsync<JsonNode>(Ct))!["id"]!;
        Assert.Equal(HttpStatusCode.OK, (await _internal.PostAsJsonAsync($"{Url}/{id}/case-file", new { }, Ct)).StatusCode);
        return id;
    }

    private async Task<(HttpStatusCode Status, JsonNode? Body)> Post(string id, string milestone, object? body = null)
    {
        var response = await _internal.PostAsJsonAsync($"{Url}/{id}/{milestone}", body ?? new { }, Ct);
        return (response.StatusCode, await response.Content.ReadFromJsonAsync<JsonNode>(Ct));
    }

    private async Task<JsonNode> Ok(string id, string milestone, object? body = null, bool changed = true)
    {
        var (status, response) = await Post(id, milestone, body);
        Assert.True(status == HttpStatusCode.OK, $"{milestone}: {status} {response}");
        Assert.Equal(changed, (bool)response!["changed"]!);
        return response;
    }

    private async Task<JsonNode> Mine(string id) => (await _customer.GetFromJsonAsync<JsonNode>($"{MeUrl}/{id}", Ct))!;

    private static IEnumerable<string> History(JsonNode application) => application["history"]!.AsArray().Select(h => (string)h!["text"]!);

    private async Task<HttpStatusCode> Supplement(string id) =>
        (await _customer.SendAsync(TestFiles.Post($"{MeUrl}/{id}/supplements",
            TestFiles.Form([TestFiles.V04().Single(f => f.Slot == "potrdilo_o_skodnem_dogajanju")]), TestFiles.Key()), Ct)).StatusCode;

    [Fact]
    public async Task From_submission_to_policy_as_the_customer_sees_it()
    {
        var id = await InProgress();

        var requested = await Ok(id, "supplement-request",
            new { round = 1, missing = new[] { "potrdilo", "fotografija_zadaj", "simulirana manjkajoča priloga" }, requestedBy = "agent" });
        await Ok(id, "supplement-request", new { round = 1, missing = new[] { "potrdilo" } }, changed: false);
        var waiting = await Mine(id);
        Assert.Equal(HttpStatusCode.Created, await Supplement(id));
        var supplemented = await Mine(id);
        await Ok(id, "offer", Offer());
        var offered = await Mine(id);
        await Ok(id, "offer-acceptance", new { offerNumber = "PON-2026-0001" });
        await Ok(id, "offer-acceptance", new { offerNumber = "PON-2026-0001" }, changed: false);
        await Ok(id, "policy", Policy);
        await Ok(id, "policy", Policy, changed: false);
        var insured = await Mine(id);

        Assert.Equal("CAKA_DOPOLNITEV", (string?)requested["status"]);
        Assert.Equal("CAKA_DOPOLNITEV", (string?)waiting["status"]);
        Assert.Null(waiting["progress"]);
        var supplement = waiting["supplement"]!;
        Assert.Equal(1, (int)supplement["round"]!);
        Assert.Equal(3, (int)supplement["maxRounds"]!);
        Assert.InRange((DateTimeOffset)supplement["deadline"]! - DateTimeOffset.UtcNow, TimeSpan.FromDays(6.9), TimeSpan.FromDays(7));
        Assert.Equal("Za nadaljevanje obdelave potrebujemo še dokumente, navedene spodaj.", (string?)supplement["message"]);
        Assert.Equal(["potrdilo_o_skodnem_dogajanju|Potrdilo o škodnem dogajanju|ni priloženo", "foto_zadaj|Fotografija zadaj|ni priložena",
                "priloga|Priloga|simulirana manjkajoča priloga"],
            supplement["missing"]!.AsArray().Select(m => $"{m!["slot"]}|{m["label"]}|{m["reason"]}"));
        Assert.False((bool)waiting["reviewed"]!);

        Assert.Equal("V_OBRAVNAVI", (string?)supplemented["status"]);
        Assert.Null(supplemented["supplement"]);

        Assert.Equal("PONUDBA", (string?)offered["status"]);
        Assert.Null(offered["progress"]);
        var offer = offered["offer"]!;
        Assert.Equal("PON-2026-0001", (string?)offer["number"]);
        Assert.Equal("1044.90", (string?)offer["total"]);
        Assert.Equal("2027-01-20", (string?)offer["validUntil"]);
        Assert.Equal(2, offer["considered"]!.AsArray().Count);
        Assert.Null(offer["vehicle"]);

        Assert.Equal("SKLENJENO", (string?)insured["status"]);
        Assert.Equal("POL-2026-0001", (string?)insured["policy"]!["number"]);
        Assert.Equal("2027-12-21", (string?)insured["policy"]!["validTo"]);
        Assert.Equal("PON-2026-0001", (string?)insured["offer"]!["number"]);
        Assert.Equal(["Vloga oddana (8 dokumentov)", "Obdelava se je začela", "Prosili smo vas za dopolnitev", "Dopolnitev poslana",
            "Ponudba pripravljena", "Ponudba sprejeta", "Polica izdana"], History(insured));

        var events = (await _internal.GetFromJsonAsync<JsonNode>($"{Url}/{id}/events", Ct))!["items"]!.AsArray();
        Assert.Equal(["ApplicationSubmitted", "CaseFileCreated", "SupplementRequested", "SupplementReceived", "OfferSent", "OfferAccepted",
            "PolicyIssued"], events.Select(e => (string)e!["type"]!));
        Assert.All(events.Skip(2).Where(e => (string?)e!["type"] != "SupplementReceived"), e => Assert.Equal("camunda", (string?)e!["actor"]));
    }

    [Fact]
    public async Task A_retried_request_is_no_change_also_after_the_customer_answered()
    {
        var id = await InProgress();
        await Ok(id, "supplement-request", new { round = 1, missing = new[] { "potrdilo" } });
        Assert.Equal(HttpStatusCode.Created, await Supplement(id));

        var retried = await Ok(id, "supplement-request", new { round = 1, missing = new[] { "potrdilo" } }, changed: false);
        var second = await Ok(id, "supplement-request", new { round = 2, missing = new[] { "fotografija_zadaj" } });

        Assert.Equal("V_OBRAVNAVI", (string?)retried["status"]);
        Assert.Equal("CAKA_DOPOLNITEV", (string?)second["status"]);
        Assert.Equal(2, (int)(await Mine(id))["supplement"]!["round"]!);
    }

    [Fact]
    public async Task After_the_deadline_the_customer_cannot_supplement_and_the_application_is_closed()
    {
        var id = await InProgress();
        await Ok(id, "supplement-request", new { round = 1, missing = new[] { "potrdilo" } });
        await using (var dataSource = NpgsqlDataSource.Create(_database.ConnectionString))
        await using (var past = dataSource.CreateCommand(
            "UPDATE applications SET supplement_request = jsonb_set(supplement_request, '{deadline}', '\"2026-01-01T00:00:00Z\"') WHERE id = @id"))
        {
            past.Parameters.AddWithValue("id", Guid.Parse(id));
            await past.ExecuteNonQueryAsync(Ct);
        }

        var late = await Supplement(id);
        await Ok(id, "closure");

        Assert.Equal(HttpStatusCode.Conflict, late);
        Assert.Equal("ZAPRTA", (string?)(await Mine(id))["status"]);
    }

    [Fact]
    public async Task The_timer_closes_an_application_whose_last_supplement_the_process_did_not_take()
    {
        var taken = await InProgress();
        var notTaken = await InProgress();
        foreach (var id in new[] { taken, notTaken })
        {
            await Ok(id, "supplement-request", new { round = 1, missing = new[] { "potrdilo" } });
            Assert.Equal(HttpStatusCode.Created, await Supplement(id));
        }

        // the process continued with the supplement: the intake agent read the documents again
        Assert.Equal(HttpStatusCode.OK, (await _internal.PutAsJsonAsync($"{Url}/{taken}/extraction", new
        {
            applicationDate = "2026-11-16",
            customer = new { id = "S-1004", name = "Luka Horvat", birthDate = "1988-11-02", licenseDate = "2007-01-15" },
            vehicle = new { registration = "LJ 14-TAD", vin = "SIM00000000000004", make = "Škoda", model = "Octavia",
                firstRegistration = "2023-03-14", powerKw = 110, km = 42000 },
            insurance = new { type = "AO+KASKO", deductible = 1 },
            certificate = new { premiumClass = 5, claims5Years = 0, foreign = false },
            missing = Array.Empty<string>(),
            confidence = 0.95,
        }, Ct)).StatusCode);

        var (closeTaken, _) = await Post(taken, "closure");
        await Ok(notTaken, "closure");

        Assert.Equal(HttpStatusCode.Conflict, closeTaken);
        Assert.Equal("ZAPRTA", (string?)(await Mine(notTaken))["status"]);
    }

    [Fact]
    public async Task The_policy_may_follow_the_offer_when_the_acceptance_was_not_recorded()
    {
        var id = await InProgress();
        await Ok(id, "offer", Offer());

        var insured = await Ok(id, "policy", Policy);

        Assert.Equal("SKLENJENO", (string?)insured["status"]);
    }

    public static TheoryData<string, string, object?> NotAllowed => new()
    {
        { "acceptance before the offer", "offer-acceptance", new { offerNumber = "PON-2026-0001" } },
        { "policy before the offer", "policy", Policy },
        { "closure without a request", "closure", null },
        { "expiry without an offer", "offer-expiry", null },
    };

    [Theory]
    [MemberData(nameof(NotAllowed))]
    public async Task A_milestone_out_of_order_is_409(string because, string milestone, object? body)
    {
        var id = await InProgress();

        var (status, problem) = await Post(id, milestone, body);

        Assert.True(status == HttpStatusCode.Conflict, because);
        Assert.Contains("V_OBRAVNAVI", (string?)problem!["detail"]);
        Assert.Equal("V_OBRAVNAVI", (string?)(await Mine(id))["status"]);
    }

    [Fact]
    public async Task Another_offer_number_and_an_old_round_are_409()
    {
        var id = await InProgress();
        await Ok(id, "supplement-request", new { round = 1, missing = new[] { "potrdilo" } });
        Assert.Equal(HttpStatusCode.Created, await Supplement(id));
        await Ok(id, "supplement-request", new { round = 2, missing = new[] { "potrdilo" } });
        Assert.Equal(HttpStatusCode.Created, await Supplement(id));

        var (oldRound, _) = await Post(id, "supplement-request", new { round = 1, missing = new[] { "potrdilo" } });
        await Ok(id, "offer", Offer());
        var (wrongOffer, problem) = await Post(id, "offer-acceptance", new { offerNumber = "PON-2026-9999" });
        var (secondOffer, _) = await Post(id, "offer", Offer("PON-2026-0002"));

        Assert.Equal(HttpStatusCode.Conflict, oldRound);
        Assert.Equal(HttpStatusCode.Conflict, wrongOffer);
        Assert.Contains("PON-2026-9999", (string?)problem!["detail"]);
        Assert.Equal(HttpStatusCode.Conflict, secondOffer);
    }

    [Fact]
    public async Task A_technician_rejects_with_a_reason_or_the_default_one()
    {
        var withReason = await InProgress();
        var withoutReason = await InProgress();

        await Ok(withReason, "rejection", new { reason = "Podatki o vozilu se ne ujemajo z registrom vozil." });
        await Ok(withReason, "rejection", new { reason = "drugi klic" }, changed: false);
        await Ok(withoutReason, "rejection", new { reason = "  " });
        var rejected = await Mine(withReason);

        Assert.Equal("ZAVRNJENA", (string?)rejected["status"]);
        Assert.True((bool)rejected["reviewed"]!);
        Assert.Equal("Podatki o vozilu se ne ujemajo z registrom vozil.", (string?)rejected["rejection"]!["reason"]);
        Assert.Equal("Vloga zavrnjena", History(rejected).Last());
        Assert.Equal("Vloge ne moremo obravnavati, ker podatki v njej niso veljavni.", (string?)(await Mine(withoutReason))["rejection"]!["reason"]);
    }

    [Fact]
    public async Task A_technicians_request_marks_the_application_reviewed()
    {
        var id = await InProgress();

        await Ok(id, "supplement-request", new { round = 1, comment = "Prosimo, pošljite čitljivo prometno dovoljenje.", requestedBy = "tehnik" });
        var waiting = await Mine(id);

        Assert.True((bool)waiting["reviewed"]!);
        Assert.Equal("Prosimo, pošljite čitljivo prometno dovoljenje.", (string?)waiting["supplement"]!["message"]);
        Assert.Empty(waiting["supplement"]!["missing"]!.AsArray());
    }

    [Fact]
    public async Task Without_a_supplement_the_application_is_closed_and_an_offer_expires()
    {
        var waiting = await InProgress();
        var offered = await InProgress();
        await Ok(waiting, "supplement-request", new { round = 1, missing = new[] { "potrdilo" } });
        await Ok(offered, "offer", Offer("PON-2026-0003"));

        await Ok(waiting, "closure");
        await Ok(waiting, "closure", changed: false);
        await Ok(offered, "offer-expiry");
        var closed = await Mine(waiting);
        var expired = await Mine(offered);

        Assert.Equal("ZAPRTA", (string?)closed["status"]);
        Assert.Null(closed["supplement"]);
        Assert.Equal("Vloga zaprta, ker dopolnitve nismo prejeli v roku", History(closed).Last());
        Assert.Equal(HttpStatusCode.Conflict, await Supplement(waiting));
        Assert.Equal("POTEKLA", (string?)expired["status"]);
        Assert.Equal("PON-2026-0003", (string?)expired["offer"]!["number"]);
        Assert.Equal("Ponudba je potekla", History(expired).Last());
        Assert.Equal(HttpStatusCode.Conflict, (await Post(offered, "offer-acceptance", new { offerNumber = "PON-2026-0003" })).Status);
    }

    [Fact]
    public async Task An_overdue_review_is_only_recorded_once_and_not_shown_to_the_customer()
    {
        var id = await InProgress();

        await Ok(id, "review-overdue");
        await Ok(id, "review-overdue", changed: false);

        var events = (await _internal.GetFromJsonAsync<JsonNode>($"{Url}/{id}/events", Ct))!["items"]!.AsArray();
        Assert.Single(events, e => (string?)e!["type"] == "ReviewOverdue");
        Assert.Equal(["Vloga oddana (8 dokumentov)", "Obdelava se je začela"], History(await Mine(id)));
        Assert.Equal("V_OBRAVNAVI", (string?)(await Mine(id))["status"]);
    }

    [Fact]
    public async Task The_vehicle_comes_from_the_offer_when_nothing_was_extracted()
    {
        var id = await InProgress();

        await Ok(id, "offer", Offer(vehicle: new { make = "Škoda", model = "Octavia", registration = "LJ 14-TAD" }, reviewed: true));
        var offered = await Mine(id);

        Assert.Equal("Škoda", (string?)offered["vehicle"]!["make"]);
        Assert.Equal("LJ 14-TAD", (string?)offered["vehicle"]!["registration"]);
        Assert.True((bool)offered["reviewed"]!);
        Assert.False(offered["offer"]!.AsObject().ContainsKey("vehicle"));
    }

    [Fact]
    public async Task The_internal_supplement_continues_a_waiting_application()
    {
        var id = await InProgress();
        await Ok(id, "supplement-request", new { round = 1, missing = new[] { "potrdilo" } });

        var response = await _internal.SendAsync(TestFiles.Post($"{Url}/{id}/supplements",
            TestFiles.Form([TestFiles.Text("sporocilo", "Potrdila nimam, vozilo zavarujem prvič.")]), TestFiles.Key()), Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("V_OBRAVNAVI", (string?)(await Mine(id))["status"]);
    }

    public static TheoryData<string, string, object, string> Invalid => new()
    {
        { "round 0", "supplement-request", new { round = 0, missing = new[] { "potrdilo" } }, "round" },
        { "nothing to ask for", "supplement-request", new { round = 1, missing = Array.Empty<string>() }, "missing" },
        { "unknown requester", "supplement-request", new { round = 1, missing = new[] { "potrdilo" }, requestedBy = "stranka" }, "requestedBy" },
        { "offer number", "offer", new { number = "P-1", mtpl = "1.00", casco = "0.00", total = "1.00", validUntil = "2027-01-01",
            tariff = "tarifa-v1", rulesVersion = "v1", justification = "x" }, "number" },
        { "amount format", "offer", new { number = "PON-2026-0001", mtpl = "412.5", casco = "0.00", total = "412.50", validUntil = "2027-01-01",
            tariff = "tarifa-v1", rulesVersion = "v1", justification = "x" }, "mtpl" },
        { "parts do not add up", "offer", new { number = "PON-2026-0001", mtpl = "412.50", casco = "0.00", total = "412.51",
            validUntil = "2027-01-01", tariff = "tarifa-v1", rulesVersion = "v1", justification = "x" }, "total" },
        { "no justification", "offer", new { number = "PON-2026-0001", mtpl = "412.50", casco = "0.00", total = "412.50",
            validUntil = "2027-01-01", tariff = "tarifa-v1", rulesVersion = "v1" }, "justification" },
        { "acceptance number", "offer-acceptance", new { offerNumber = "x" }, "offerNumber" },
        { "policy period", "policy", new { number = "POL-2026-0001", validFrom = "2027-01-01", validTo = "2026-01-01", fileName = "p.pdf" }, "validTo" },
        { "policy number", "policy", new { number = "PON-2026-0001", validFrom = "2026-12-22", validTo = "2027-12-21", fileName = "p.pdf" }, "number" },
    };

    [Theory]
    [MemberData(nameof(Invalid))]
    public async Task Invalid_milestones_are_400(string because, string milestone, object body, string field)
    {
        var id = await InProgress();

        var (status, problem) = await Post(id, milestone, body);

        Assert.True(status == HttpStatusCode.BadRequest, because);
        Assert.NotNull(problem!["errors"]![field]);
    }

    [Fact]
    public async Task A_milestone_of_an_unknown_application_is_404()
    {
        var (status, _) = await Post(Guid.NewGuid().ToString(), "closure");

        Assert.Equal(HttpStatusCode.NotFound, status);
    }
}

public sealed class MissingDocumentsTests
{
    [Theory]
    [InlineData("potrdilo", "potrdilo_o_skodnem_dogajanju", "Potrdilo o škodnem dogajanju", "ni priloženo")]
    [InlineData("potrdilo_o_skodnem_dogajanju", "potrdilo_o_skodnem_dogajanju", "Potrdilo o škodnem dogajanju", "ni priloženo")]
    [InlineData("prometno_dovoljenje", "prometno_dovoljenje", "Prometno dovoljenje", "ni priloženo")]
    [InlineData("fotografija_zadaj", "foto_zadaj", "Fotografija zadaj", "ni priložena")]
    [InlineData("foto_stevec", "foto_stevec", "Fotografija števec km", "ni priložena")]
    [InlineData(" Fotografija_Levo ", "foto_levo", "Fotografija levo", "ni priložena")]
    [InlineData("fotografija_strop", "priloga", "Priloga", "fotografija_strop")]
    [InlineData("simulirana manjkajoča priloga", "priloga", "Priloga", "simulirana manjkajoča priloga")]
    public void Codes_become_slots(string code, string slot, string label, string reason)
    {
        var missing = MissingDocuments.Map(code);

        Assert.Equal((slot, label, reason), (missing.Slot, missing.Label, missing.Reason));
    }

    [Fact]
    public void Repeated_codes_are_asked_for_once() =>
        Assert.Single(MissingDocuments.Map(["potrdilo", "potrdilo_o_skodnem_dogajanju", " "]));

    [Fact]
    public void Unknown_codes_share_one_attachment_slot()
    {
        var missing = MissingDocuments.Map(["datum rojstva", "potrdilo", "simulirana manjkajoča priloga", "datum rojstva"]);

        Assert.Equal(["priloga", "potrdilo_o_skodnem_dogajanju"], missing.Select(m => m.Slot));
        Assert.Equal("datum rojstva, simulirana manjkajoča priloga", missing.Single(m => m.Slot == "priloga").Reason);
    }

    [Fact]
    public void The_message_says_what_is_missing_unless_a_technician_wrote_one()
    {
        Assert.StartsWith("Za izračun premije potrebujemo še potrdilo", MissingDocuments.Message(MissingDocuments.Map(["potrdilo"]), null));
        Assert.Equal("Za kasko potrebujemo še fotografije vozila, navedene spodaj.",
            MissingDocuments.Message(MissingDocuments.Map(["fotografija_zadaj", "foto_levo"]), null));
        Assert.Equal("Pošljite še eno fotografijo.", MissingDocuments.Message(MissingDocuments.Map(["potrdilo"]), " Pošljite še eno fotografijo. "));
    }
}
