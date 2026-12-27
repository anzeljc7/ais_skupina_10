using System.Collections.Concurrent;
using Confluent.Kafka;
using Insurance.Events;

namespace Insurance.TestSupport;

/// <summary>Application events a service published; can be made to fail like an unreachable Kafka.</summary>
public sealed class FakeEvents : IApplicationEventPublisher
{
    public ConcurrentQueue<ApplicationEvent> Published { get; } = new();

    public bool Unavailable { get; set; }

    public Task PublishAsync(ApplicationEvent applicationEvent, CancellationToken ct)
    {
        if (Unavailable)
        {
            throw new KafkaException(ErrorCode.Local_Transport);
        }

        Published.Enqueue(applicationEvent);
        return Task.CompletedTask;
    }
}
