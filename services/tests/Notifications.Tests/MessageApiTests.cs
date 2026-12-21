using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Insurance.TestSupport;
using Microsoft.Extensions.DependencyInjection;
using Notifications.Api.Integration;
using static Notifications.Tests.TestEvents;

namespace Notifications.Tests;

/// <summary>The customer's inbox: messages from application events, newest first, read and unread, only the customer's own.</summary>
public sealed class MessageApiTests : IDisposable
{
    private const string Url = "/api/v1/me/messages";
    private readonly NotificationsApiFactory _factory;
    private readonly string _owner = TestTokens.NewCustomer();
    private readonly HttpClient _client;
    private readonly CustomerNotifier _notifier;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public MessageApiTests(PostgresFixture database)
    {
        _factory = new NotificationsApiFactory(database);
        _client = _factory.CustomerClient(_owner);
        _notifier = _factory.Services.GetRequiredService<CustomerNotifier>();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private async Task<JsonArray> Messages(HttpClient? client = null) =>
        (await (client ?? _client).GetFromJsonAsync<JsonNode>(Url, Ct))!["items"]!.AsArray();

    [Fact]
    public async Task Messages_are_listed_newest_first_with_the_contract_fields()
    {
        var application = Guid.NewGuid();
        var offered = new DateTimeOffset(2026, 12, 2, 9, 15, 34, TimeSpan.Zero); // PostgreSQL keeps microseconds; a whole second compares exactly
        await _notifier.HandleAsync(Offer(_owner, applicationId: application, at: offered), Ct);
        await _notifier.HandleAsync(Policy(_owner) with { ApplicationId = application }, Ct);

        var items = await Messages();

        Assert.Equal(["policy", "offer"], items.Select(m => (string)m!["kind"]!));
        var offer = items[1]!.AsObject();
        Assert.Equal(["id", "at", "applicationId", "kind", "read", "subject", "body"], offer.Select(p => p.Key));
        Assert.Equal(application, (Guid)offer["applicationId"]!);
        Assert.Equal(offered, (DateTimeOffset)offer["at"]!);
        Assert.False((bool)offer["read"]!);
        Assert.Equal("Ponudba za Škoda Octavia je pripravljena", (string?)offer["subject"]);
    }

    [Fact]
    public async Task A_message_is_marked_read_and_unread_idempotently()
    {
        await _notifier.HandleAsync(Offer(_owner), Ct);
        var id = (string)(await Messages())[0]!["id"]!;

        Assert.Equal(HttpStatusCode.NoContent, (await _client.PostAsync($"{Url}/{id}/read", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _client.PostAsync($"{Url}/{id}/read", null, Ct)).StatusCode);
        Assert.True((bool)(await Messages())[0]!["read"]!);

        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"{Url}/{id}/read", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"{Url}/{id}/read", Ct)).StatusCode);
        Assert.False((bool)(await Messages())[0]!["read"]!);
    }

    [Fact]
    public async Task Another_customers_message_is_not_found()
    {
        await _notifier.HandleAsync(Offer(_owner), Ct);
        var id = (string)(await Messages())[0]!["id"]!;
        using var other = _factory.CustomerClient(TestTokens.NewCustomer());

        Assert.Empty(await Messages(other));
        var response = await other.PostAsync($"{Url}/{id}/read", null, Ct);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"{Url}/{id}/read", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PostAsync($"{Url}/{Guid.NewGuid()}/read", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PostAsync($"{Url}/m1/read", null, Ct)).StatusCode);
    }

    [Fact]
    public async Task A_repeated_event_gives_one_message()
    {
        var e = Offer(_owner);

        await _notifier.HandleAsync(e, Ct);
        await _notifier.HandleAsync(e, Ct);

        Assert.Single(await Messages());
    }

    [Fact]
    public async Task Processing_steps_and_applications_without_owner_leave_no_message()
    {
        await _notifier.HandleAsync(Of("CaseFileCreated", _owner, progress: "spis", text: "Obdelava se je začela"), Ct);
        await _notifier.HandleAsync(Offer(owner: null), Ct);

        Assert.Empty(await Messages());
    }

    [Fact]
    public async Task The_inbox_needs_the_customers_token_for_notifications()
    {
        using var anonymous = _factory.CreateClient();
        using var withoutRole = _factory.CreateClient();
        withoutRole.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.Customer(_owner, "notifications", roles: ["default-roles-ais10"]));
        using var otherAudience = _factory.CreateClient();
        otherAudience.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Customer(_owner, "applications"));

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Url, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await withoutRole.GetAsync(Url, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await otherAudience.GetAsync(Url, Ct)).StatusCode);
    }
}
