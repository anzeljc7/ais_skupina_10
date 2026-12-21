using System.Text.Json;
using Applications.Api.Contracts;
using Applications.Api.Data;
using Applications.Api.Domain;
using Confluent.Kafka;
using Insurance.Events;
using Npgsql;

namespace Applications.Api.Integration;

/// <summary>
/// Outbox dispatcher to Kafka: every event of the log goes to the topic application-events in log order, with what a
/// reader needs to tell the customer (owner, readable number, status and processing step after the event, history
/// text, vehicle). An event is marked (published_at) only after the broker acknowledged it, so a crash publishes it
/// again; readers drop repeats by the event id.
/// Configuration: Kafka:BootstrapServers (without it nothing is published), Events:PollInterval (default 00:00:01).
/// </summary>
public sealed partial class EventDispatcher(NpgsqlDataSource dataSource, IApplicationEventPublisher publisher, IConfiguration configuration,
    TimeProvider clock, ILogger<EventDispatcher> logger) : BackgroundService
{
    private const int BatchSize = 100;
    private const long LockKey = 0x4556454E; // "EVEN": one event dispatcher at a time
    private static readonly TimeSpan Backoff = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.IsNullOrEmpty(configuration[KafkaSetup.BootstrapServersKey]))
        {
            return;
        }

        var interval = configuration.GetValue("Events:PollInterval", TimeSpan.FromSeconds(1));
        while (!stoppingToken.IsCancellationRequested)
        {
            var wait = interval;
            try
            {
                if (await DispatchAsync(stoppingToken).ConfigureAwait(false) == BatchSize)
                {
                    wait = TimeSpan.Zero;
                }
            }
            catch (Exception e) when (e is KafkaException or NpgsqlException)
            {
                LogUnavailable(logger, e.Message);
                wait = Backoff;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // anything else must not stop the service; the event stays pending and is tried again
                LogFailed(logger, e);
                wait = Backoff;
            }

            await Task.Delay(wait, clock, stoppingToken).ConfigureAwait(false);
        }
    }

    private sealed record Pending(long Sequence, Guid Id, Guid ApplicationId, string Type, DateTimeOffset OccurredAt, string Actor,
        string Payload, string Reference, string? Owner);

    /// <summary>Publishes pending events in order, at most one batch; stops at the first failure. Returns the number published.</summary>
    public async Task<int> DispatchAsync(CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var held = await Locks.TryAsync(connection, LockKey, ct).ConfigureAwait(false);
        if (held is null)
        {
            return 0;
        }

        var pending = new List<Pending>();
        await using (var select = new NpgsqlCommand($"""
            SELECT e.sequence, e.id, e.application_id, e.type, e.occurred_at, e.actor, e.payload::text, a.reference, a.owner
            FROM events e JOIN applications a ON a.id = e.application_id
            WHERE e.published_at IS NULL
            ORDER BY e.sequence LIMIT {BatchSize}
            """, connection))
        await using (var reader = await select.ExecuteReaderAsync(ct).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                pending.Add(new Pending(reader.GetInt64(0), reader.GetGuid(1), reader.GetGuid(2), reader.GetString(3),
                    reader.GetFieldValue<DateTimeOffset>(4), reader.GetString(5), reader.GetString(6), reader.GetString(7),
                    reader.IsDBNull(8) ? null : reader.GetString(8)));
            }
        }

        if (pending.Count == 0)
        {
            return 0;
        }

        var applicationIds = pending.Select(e => e.ApplicationId).Distinct().ToArray();
        var logs = await ReadLogsAsync(connection, applicationIds, pending[^1].Sequence, ct).ConfigureAwait(false);
        var vehicles = await CustomerStore.VehiclesAsync(connection, null, applicationIds, ct).ConfigureAwait(false);

        // each event is marked as soon as the broker has it, so a later failure keeps what was passed on
        var published = 0;
        foreach (var e in pending)
        {
            var types = logs[e.ApplicationId].Where(l => l.Sequence <= e.Sequence).Select(l => l.Type).ToList();
            await publisher.PublishAsync(ToApplicationEvent(e, types, vehicles.GetValueOrDefault(e.ApplicationId)), ct).ConfigureAwait(false);
            await using var mark = new NpgsqlCommand("UPDATE events SET published_at = @now WHERE sequence = @sequence", connection);
            mark.Parameters.AddWithValue("now", clock.GetUtcNow());
            mark.Parameters.AddWithValue("sequence", e.Sequence);
            await mark.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            published++;
        }

        return published;
    }

    /// <summary>The event types of each application up to the given sequence, in log order.</summary>
    private static async Task<Dictionary<Guid, List<(long Sequence, string Type)>>> ReadLogsAsync(NpgsqlConnection connection,
        Guid[] applicationIds, long upTo, CancellationToken ct)
    {
        var logs = applicationIds.ToDictionary(id => id, _ => new List<(long, string)>());
        await using var command = new NpgsqlCommand("""
            SELECT application_id, sequence, type FROM events
            WHERE application_id = ANY(@ids) AND sequence <= @upTo
            ORDER BY sequence
            """, connection);
        command.Parameters.AddWithValue("ids", applicationIds);
        command.Parameters.AddWithValue("upTo", upTo);
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            logs[reader.GetGuid(0)].Add((reader.GetInt64(1), reader.GetString(2)));
        }

        return logs;
    }

    /// <summary>The event as readers see it; types are the application's events up to and including this one.</summary>
    private static ApplicationEvent ToApplicationEvent(Pending e, IReadOnlyList<string> types, VehicleSummary? vehicle)
    {
        var status = types.Select(CustomerView.StatusAfter).LastOrDefault(s => s is not null) ?? ApplicationStatus.Submitted;
        using var payload = JsonDocument.Parse(e.Payload);
        var documentCount = payload.RootElement.ValueKind == JsonValueKind.Object
            && payload.RootElement.TryGetProperty("documentIds", out var ids) && ids.ValueKind == JsonValueKind.Array
            ? ids.GetArrayLength()
            : 0;
        return new ApplicationEvent(e.Id, e.Sequence, e.ApplicationId, e.Reference, e.Owner, e.Type, e.OccurredAt, e.Actor, status,
            CustomerView.ProgressAfter(status, types), CustomerView.HistoryText(e.Type, documentCount),
            vehicle is null ? null : new EventVehicle(vehicle.Make, vehicle.Model, vehicle.Registration),
            payload.RootElement.Clone());
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Application events not passed on to Kafka, retrying: {Reason}")]
    private static partial void LogUnavailable(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Application events not passed on to Kafka, retrying")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
