using Confluent.Kafka;
using Confluent.Kafka.Admin;

namespace Insurance.Events;

/// <summary>The topic application-events, created if it does not exist.</summary>
public static class KafkaSetup
{
    /// <summary>Configuration key of the bootstrap servers; without it a service does not use Kafka.</summary>
    public const string BootstrapServersKey = "Kafka:BootstrapServers";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Creates the topic with its partitions unless it exists, so producer and consumer may start in any order (a topic
    /// the broker creates on its own would have one partition).
    /// </summary>
    public static async Task EnsureTopicAsync(string bootstrapServers)
    {
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = bootstrapServers }).Build();
        try
        {
            await admin.CreateTopicsAsync(
                [new TopicSpecification { Name = ApplicationEvents.Topic, NumPartitions = ApplicationEvents.Partitions, ReplicationFactor = 1 }],
                new CreateTopicsOptions { RequestTimeout = Timeout, OperationTimeout = Timeout }).ConfigureAwait(false);
        }
        catch (CreateTopicsException e) when (e.Results.All(r => r.Error.Code is ErrorCode.TopicAlreadyExists or ErrorCode.NoError))
        {
            // created before, or by the other service just now
        }
    }
}
