using System.Collections.Concurrent;
using Insurance.Common.Process;

namespace Insurance.TestSupport;

/// <summary>Messages a service published to the process; can be made to fail like an unreachable Camunda.</summary>
public sealed class FakeProcess : IProcessMessages
{
    public ConcurrentQueue<ProcessMessage> Published { get; } = new();

    public bool Unavailable { get; set; }

    public Task PublishAsync(ProcessMessage message, CancellationToken ct)
    {
        if (Unavailable)
        {
            throw new ProcessUnavailableException("test: Camunda is down");
        }

        Published.Enqueue(message);
        return Task.CompletedTask;
    }
}
