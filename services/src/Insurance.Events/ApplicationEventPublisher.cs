using Confluent.Kafka;

namespace Insurance.Events;

/// <summary>Passes an application event on; returns once it is stored (Kafka: acknowledged by the broker).</summary>
public interface IApplicationEventPublisher
{
    Task PublishAsync(ApplicationEvent applicationEvent, CancellationToken ct);
}

/// <summary>
/// Publishes to the topic application-events with the application id as key, so the events of one application stay in
/// order on one partition. Idempotent producer, acknowledged by all replicas; a broker that does not answer fails the
/// call after the message timeout instead of holding the dispatcher. The producer is created on first use.
/// </summary>
public sealed class KafkaApplicationEventPublisher(string bootstrapServers) : IApplicationEventPublisher, IDisposable
{
    private readonly Lazy<IProducer<string, string>> _producer = new(() => new ProducerBuilder<string, string>(new ProducerConfig
    {
        BootstrapServers = bootstrapServers,
        ClientId = "applications",
        Acks = Acks.All,
        EnableIdempotence = true,
        MessageTimeoutMs = 10_000,
    }).Build());

    private volatile bool _topicReady;

    public async Task PublishAsync(ApplicationEvent applicationEvent, CancellationToken ct)
    {
        if (!_topicReady)
        {
            await KafkaSetup.EnsureTopicAsync(bootstrapServers).ConfigureAwait(false);
            _topicReady = true;
        }

        await _producer.Value.ProduceAsync(ApplicationEvents.Topic, new Message<string, string>
        {
            Key = applicationEvent.ApplicationId.ToString(),
            Value = ApplicationEvents.Serialize(applicationEvent),
        }, ct).ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (_producer.IsValueCreated)
        {
            _producer.Value.Flush(TimeSpan.FromSeconds(5));
            _producer.Value.Dispose();
        }
    }
}
