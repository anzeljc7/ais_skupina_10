using System.Text.Json;
using Confluent.Kafka;
using Insurance.Events;

namespace Notifications.Api.Integration;

/// <summary>
/// Reads the topic application-events (consumer group notifications) and handles each event before committing its
/// offset; events of one application come in order (one partition per key). A failure (database down) retries the
/// same event; an event that cannot be read is logged and skipped. Configuration: Kafka:BootstrapServers (without it
/// the consumer does not start), Kafka:GroupId (default notifications).
/// </summary>
public sealed partial class EventConsumer(CustomerNotifier handler, IConfiguration configuration, ILogger<EventConsumer> logger)
    : BackgroundService
{
    private static readonly TimeSpan Backoff = TimeSpan.FromSeconds(5);

    // Consume blocks its thread, so the loop runs on its own instead of a pool thread
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.Factory.StartNew(() => RunAsync(stoppingToken), stoppingToken, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();

    private async Task RunAsync(CancellationToken ct)
    {
        if (configuration[KafkaSetup.BootstrapServersKey] is not { Length: > 0 } servers)
        {
            return;
        }

        // a failure the loop does not expect starts a new consumer instead of stopping the service
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await ConsumeAsync(servers, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // shutting down
            }
            catch (Exception e)
            {
                LogRestarting(logger, e);
                await Task.Delay(Backoff, ct).ConfigureAwait(false);
            }
        }
    }

    private async Task ConsumeAsync(string servers, CancellationToken ct)
    {
        await EnsureTopicAsync(servers, ct).ConfigureAwait(false);
        using var consumer = new ConsumerBuilder<string, string>(new ConsumerConfig
        {
            BootstrapServers = servers,
            GroupId = configuration["Kafka:GroupId"] ?? "notifications",
            ClientId = "notifications",
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnableAutoCommit = false,
        }).Build();
        consumer.Subscribe(ApplicationEvents.Topic);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                ConsumeResult<string, string> result;
                try
                {
                    result = consumer.Consume(ct);
                }
                catch (ConsumeException e)
                {
                    LogConsumeFailed(logger, e.Error.Reason);
                    continue;
                }

                await HandleAsync(result, ct).ConfigureAwait(false);
                try
                {
                    consumer.Commit(result);
                }
                catch (KafkaException e)
                {
                    // e.g. during a rebalance; the event comes again and is recognised as handled
                    LogCommitFailed(logger, e.Error.Reason);
                }
            }
        }
        finally
        {
            consumer.Close();
        }
    }

    private async Task EnsureTopicAsync(string servers, CancellationToken ct)
    {
        while (true)
        {
            try
            {
                await KafkaSetup.EnsureTopicAsync(servers).ConfigureAwait(false);
                return;
            }
            catch (KafkaException e)
            {
                LogBrokerUnavailable(logger, e.Message);
                await Task.Delay(Backoff, ct).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Handles the event, retrying until it succeeds; an unreadable event is skipped.</summary>
    private async Task HandleAsync(ConsumeResult<string, string> result, CancellationToken ct)
    {
        while (true)
        {
            try
            {
                await handler.HandleAsync(ApplicationEvents.Deserialize(result.Message.Value), ct).ConfigureAwait(false);
                return;
            }
            catch (JsonException e)
            {
                LogUnreadable(logger, result.TopicPartitionOffset.ToString(), e.Message);
                return;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                LogRetrying(logger, result.TopicPartitionOffset.ToString(), e.Message);
                await Task.Delay(Backoff, ct).ConfigureAwait(false);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Kafka not reachable, retrying: {Reason}")]
    private static partial void LogBrokerUnavailable(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Kafka consumer failed, starting it again")]
    private static partial void LogRestarting(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Offset not committed, the event will come again: {Reason}")]
    private static partial void LogCommitFailed(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reading from Kafka failed: {Reason}")]
    private static partial void LogConsumeFailed(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Application event {Position} cannot be read and is skipped: {Reason}")]
    private static partial void LogUnreadable(ILogger logger, string position, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Application event {Position} not handled, retrying: {Reason}")]
    private static partial void LogRetrying(ILogger logger, string position, string reason);
}
