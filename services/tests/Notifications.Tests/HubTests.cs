using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Insurance.TestSupport;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Notifications.Api.Integration;
using static Notifications.Tests.TestEvents;

namespace Notifications.Tests;

/// <summary>Live events on /hubs/customer: only to the owner of the application, token in the query as a browser sends it.</summary>
public sealed class HubTests : IAsyncDisposable
{
    private static readonly string[] EventNames =
        ["ApplicationUpdated", "SupplementRequested", "OfferReady", "PolicyIssued", "ApplicationRejected", "ApplicationClosed", "OfferExpired", "MessageReceived"];

    private readonly NotificationsApiFactory _factory;
    private readonly CustomerNotifier _notifier;
    private readonly List<HubConnection> _connections = [];
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public HubTests(PostgresFixture database)
    {
        _factory = new NotificationsApiFactory(database);
        _notifier = _factory.Services.GetRequiredService<CustomerNotifier>();
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var connection in _connections)
        {
            await connection.DisposeAsync();
        }

        await _factory.DisposeAsync();
    }

    /// <summary>Connects over WebSockets with the token in the query parameter access_token; returns what arrives.</summary>
    private async Task<Channel<(string Name, JsonElement Content)>> Connect(string customer)
    {
        var token = TestTokens.Customer(customer, "notifications");
        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(_factory.Server.BaseAddress, "hubs/customer"), o =>
            {
                o.Transports = HttpTransportType.WebSockets;
                o.SkipNegotiation = true;
                o.WebSocketFactory = (context, ct) =>
                    new ValueTask<System.Net.WebSockets.WebSocket>(_factory.Server.CreateWebSocketClient()
                        .ConnectAsync(new UriBuilder(context.Uri) { Query = "access_token=" + token }.Uri, ct));
            })
            .Build();
        var received = Channel.CreateUnbounded<(string, JsonElement)>();
        foreach (var name in EventNames)
        {
            connection.On<JsonElement>(name, content => received.Writer.TryWrite((name, content)));
        }

        await connection.StartAsync(Ct);
        _connections.Add(connection);
        return received;
    }

    private static async Task<(string Name, JsonElement Content)> Next(Channel<(string Name, JsonElement Content)> received)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        return await received.Reader.ReadAsync(timeout.Token);
    }

    [Fact]
    public async Task The_owner_receives_the_event_and_the_message()
    {
        var owner = TestTokens.NewCustomer();
        var received = await Connect(owner);
        var e = Offer(owner);

        await _notifier.HandleAsync(e, Ct);

        var (name, offer) = await Next(received);
        Assert.Equal("OfferReady", name);
        Assert.Equal(e.ApplicationId, offer.GetProperty("applicationId").GetGuid());
        Assert.Equal("857.90", offer.GetProperty("offer").GetProperty("total").GetString());
        Assert.Equal("2027-01-01", offer.GetProperty("offer").GetProperty("validUntil").GetString());
        Assert.True(offer.TryGetProperty("occurredAt", out _));

        var (messageName, message) = await Next(received);
        Assert.Equal("MessageReceived", messageName);
        using var client = _factory.CustomerClient(owner);
        var stored = (await client.GetFromJsonAsync<JsonNode>("/api/v1/me/messages", Ct))!["items"]![0]!;
        Assert.Equal((string?)stored["id"], message.GetProperty("id").GetString());
        Assert.Equal("offer", message.GetProperty("kind").GetString());
        Assert.False(message.GetProperty("read").GetBoolean());
    }

    [Fact]
    public async Task A_processing_step_arrives_as_application_updated()
    {
        var owner = TestTokens.NewCustomer();
        var received = await Connect(owner);

        await _notifier.HandleAsync(Of("ExtractedDataRecorded", owner, progress: "podatki", text: "Podatki iz dokumentov prebrani", vehicle: Octavia), Ct);

        var (name, updated) = await Next(received);
        Assert.Equal("ApplicationUpdated", name);
        Assert.Equal(("V_OBRAVNAVI", "podatki", "Podatki iz dokumentov prebrani"),
            (updated.GetProperty("status").GetString(), updated.GetProperty("progress").GetString(), updated.GetProperty("text").GetString()));
        Assert.Equal("Octavia", updated.GetProperty("vehicle").GetProperty("model").GetString());
        Assert.False(received.Reader.TryRead(out _));
    }

    [Fact]
    public async Task Another_customer_and_a_repeated_event_receive_nothing()
    {
        var owner = TestTokens.NewCustomer();
        var mine = await Connect(owner);
        var others = await Connect(TestTokens.NewCustomer());
        var e = Supplement(owner, Certificate);

        await _notifier.HandleAsync(e, Ct);
        await _notifier.HandleAsync(e, Ct);
        await _notifier.HandleAsync(Policy(owner), Ct);

        Assert.Equal(["SupplementRequested", "MessageReceived", "PolicyIssued", "MessageReceived"],
            [(await Next(mine)).Name, (await Next(mine)).Name, (await Next(mine)).Name, (await Next(mine)).Name]);
        Assert.False(others.Reader.TryRead(out _));
    }

    [Fact]
    public async Task The_hub_needs_the_customers_token()
    {
        using var client = _factory.CreateClient();
        var token = TestTokens.Customer(TestTokens.NewCustomer(), "notifications");

        var anonymous = await client.PostAsync("/hubs/customer/negotiate?negotiateVersion=1", null, Ct);
        var inQuery = await client.PostAsync($"/hubs/customer/negotiate?negotiateVersion=1&access_token={token}", null, Ct);
        var elsewhere = await client.GetAsync($"/api/v1/me/messages?access_token={token}", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.OK, inQuery.StatusCode);
        // only the hub reads the token from the query; elsewhere it must be a header
        Assert.Equal(HttpStatusCode.Unauthorized, elsewhere.StatusCode);
    }
}
