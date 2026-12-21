using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Applications.Api.Integration;
using Insurance.TestSupport;
using Microsoft.Extensions.DependencyInjection;

namespace Applications.Tests;

/// <summary>The outbox dispatcher passes submissions and supplements on to the process, once and in order.</summary>
public sealed class ProcessDispatcherTests : IDisposable
{
    private const string Url = "/api/v1/applications";
    private readonly ApplicationsApiFactory _factory;
    private readonly HttpClient _client;
    private readonly ProcessDispatcher _dispatcher;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ProcessDispatcherTests(PostgresFixture database)
    {
        _factory = new ApplicationsApiFactory(database);
        _client = _factory.CreateClient();
        _dispatcher = _factory.Services.GetRequiredService<ProcessDispatcher>();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private async Task<Guid> Submit()
    {
        var response = await _client.SendAsync(TestFiles.Post(Url, TestFiles.Form([TestFiles.Text("vloga", "Prosim za zavarovanje.")]),
            TestFiles.Key()), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (Guid)(await response.Content.ReadFromJsonAsync<JsonNode>(Ct))!["id"]!;
    }

    /// <summary>Dispatches until nothing is pending (other tests leave their events pending too).</summary>
    private async Task Drain()
    {
        while (await _dispatcher.DispatchAsync(Ct) > 0)
        {
        }
    }

    private List<Insurance.Common.Process.ProcessMessage> MessagesOf(Guid id) =>
        _factory.Process.Published.Where(m => m.CorrelationKey == id.ToString()).ToList();

    [Fact]
    public async Task A_submission_starts_the_process_once()
    {
        var id = await Submit();

        await Drain();
        await Drain();

        var start = Assert.Single(MessagesOf(id));
        Assert.Equal(("application-received", $"application-received:{id}", TimeSpan.Zero), (start.Name, start.MessageId, start.TimeToLive));
        Assert.Equal(id.ToString(), start.Variables!["applicationId"]);
    }

    [Fact]
    public async Task A_supplement_continues_the_process_after_its_start()
    {
        var id = await Submit();
        await _client.PostAsync($"{Url}/{id}/case-file", null, Ct);
        await _client.PostAsJsonAsync($"{Url}/{id}/supplement-request", new { round = 1, missing = new[] { "potrdilo" } }, Ct);
        var supplement = await _client.SendAsync(TestFiles.Post($"{Url}/{id}/supplements",
            TestFiles.Form([TestFiles.Text("sporocilo", "Potrdilo pošljem jutri.")]), TestFiles.Key()), Ct);
        Assert.Equal(HttpStatusCode.Created, supplement.StatusCode);

        await Drain();

        var messages = MessagesOf(id);
        Assert.Equal(["application-received", "supplement-received"], messages.Select(m => m.Name));
        // one message per supplement event (its id), so each round is its own message
        Assert.Matches("^supplement-received:[0-9a-f-]{36}$", messages[1].MessageId);
        Assert.True(messages[1].TimeToLive > TimeSpan.Zero);
        Assert.Null(messages[1].Variables);
    }

    [Fact]
    public async Task Nothing_is_marked_while_camunda_is_unavailable()
    {
        var id = await Submit();
        _factory.Process.Unavailable = true;

        await Assert.ThrowsAsync<Insurance.Common.Process.ProcessUnavailableException>(() => _dispatcher.DispatchAsync(Ct));
        _factory.Process.Unavailable = false;
        await Drain();

        Assert.Single(MessagesOf(id));
    }
}
