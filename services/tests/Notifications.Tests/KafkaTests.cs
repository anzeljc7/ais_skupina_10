using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Confluent.Kafka;
using Insurance.Events;
using Insurance.TestSupport;
using Testcontainers.Kafka;
using static Notifications.Tests.TestEvents;

namespace Notifications.Tests;

/// <summary>A Kafka broker (same image as docker compose) for the tests of the whole path through Kafka.</summary>
public sealed class KafkaFixture : IAsyncLifetime
{
    private readonly KafkaContainer _container = new KafkaBuilder("apache/kafka:4.4.0").Build();

    public string BootstrapServers => $"{_container.Hostname}:{_container.GetMappedPublicPort(9092)}";

    public async ValueTask InitializeAsync() => await _container.StartAsync();

    public async ValueTask DisposeAsync() => await _container.DisposeAsync();
}

/// <summary>Applications' publisher → topic application-events → Notifications' consumer → the customer's inbox.</summary>
public sealed class KafkaTests(PostgresFixture database, KafkaFixture kafka) : IClassFixture<KafkaFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<JsonArray> WaitForMessages(HttpClient client, int count)
    {
        for (var i = 0; i < 120; i++)
        {
            var items = (await client.GetFromJsonAsync<JsonNode>("/api/v1/me/messages", Ct))!["items"]!.AsArray();
            if (items.Count >= count)
            {
                return items;
            }

            await Task.Delay(250, Ct);
        }

        throw new TimeoutException($"fewer than {count} messages after 30 s");
    }

    [Fact]
    public async Task An_event_published_by_applications_reaches_the_customers_inbox_once()
    {
        await using var factory = new NotificationsApiFactory(database, kafka.BootstrapServers);
        using var client = factory.CustomerClient(TestTokens.NewCustomer());
        var owner = TestTokens.NewCustomer();
        using var ownerClient = factory.CustomerClient(owner);
        using var publisher = new KafkaApplicationEventPublisher(kafka.BootstrapServers);
        var offer = Offer(owner);

        // an unreadable record before the events is skipped, it does not stop the consumer
        using (var producer = new ProducerBuilder<string, string>(new ProducerConfig { BootstrapServers = kafka.BootstrapServers }).Build())
        {
            await KafkaSetup.EnsureTopicAsync(kafka.BootstrapServers);
            await producer.ProduceAsync(ApplicationEvents.Topic, new Message<string, string> { Key = "x", Value = "not json" }, Ct);
        }

        await publisher.PublishAsync(offer, Ct);
        await publisher.PublishAsync(offer, Ct);
        await publisher.PublishAsync(Policy(owner) with { ApplicationId = offer.ApplicationId }, Ct);

        var items = await WaitForMessages(ownerClient, 2);
        Assert.Equal(["policy", "offer"], items.Select(m => (string)m!["kind"]!));
        await Task.Delay(1000, Ct);
        Assert.Equal(2, (await WaitForMessages(ownerClient, 2)).Count);
        Assert.Empty((await client.GetFromJsonAsync<JsonNode>("/api/v1/me/messages", Ct))!["items"]!.AsArray());
    }
}
