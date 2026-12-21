using Applications.Api.Domain;
using Insurance.Common.Process;
using Npgsql;

namespace Applications.Api.Integration;

/// <summary>
/// Outbox dispatcher to the process: every ApplicationSubmitted starts the process (message application-received with
/// the variable applicationId) and every SupplementReceived continues it (supplement-received), in the order of the
/// event log. An event is marked (process_published_at) only after Camunda accepted the message, so a crash publishes
/// it again; the message id makes that a no-op for a buffered message, and a running instance ignores a second start.
/// Configuration: Process:Dispatch (default true), Process:PollInterval (default 00:00:01), Camunda:* for the client.
/// </summary>
public sealed partial class ProcessDispatcher(NpgsqlDataSource dataSource, IProcessMessages process, IConfiguration configuration,
    TimeProvider clock, ILogger<ProcessDispatcher> logger) : BackgroundService
{
    public const string ApplicationReceived = "application-received";
    public const string SupplementReceived = "supplement-received";
    private const int BatchSize = 20;

    // A start message must not wait: buffered while an instance for the application is active, it would start a second
    // instance once the first ends. A supplement may arrive just before the process waits for it (R_dop), so it waits.
    private static readonly TimeSpan SupplementTimeToLive = TimeSpan.FromHours(1);
    private static readonly TimeSpan Backoff = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Process:Dispatch", true))
        {
            return;
        }

        var interval = configuration.GetValue("Process:PollInterval", TimeSpan.FromSeconds(1));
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
            catch (Exception e) when (e is ProcessUnavailableException or NpgsqlException or InvalidOperationException)
            {
                LogUnavailable(logger, e.Message);
                wait = Backoff;
            }

            await Task.Delay(wait, clock, stoppingToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Publishes pending events in order, at most one batch; stops at the first failure so that a supplement never
    /// overtakes its application. Returns the number of events passed on.
    /// </summary>
    public async Task<int> DispatchAsync(CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var tx = await connection.BeginTransactionAsync(ct).ConfigureAwait(false);
        var pending = new List<(long Sequence, Guid Id, Guid ApplicationId, string Type)>();
        await using (var select = new NpgsqlCommand($"""
            SELECT sequence, id, application_id, type FROM events
            WHERE process_published_at IS NULL AND type IN ('{EventTypes.ApplicationSubmitted}', '{EventTypes.SupplementReceived}')
            ORDER BY sequence LIMIT {BatchSize}
            FOR UPDATE SKIP LOCKED
            """, connection, tx))
        await using (var reader = await select.ExecuteReaderAsync(ct).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                pending.Add((reader.GetInt64(0), reader.GetGuid(1), reader.GetGuid(2), reader.GetString(3)));
            }
        }

        var published = 0;
        try
        {
            foreach (var e in pending)
            {
                await process.PublishAsync(Message(e.Type, e.Id, e.ApplicationId), ct).ConfigureAwait(false);
                await using var mark = new NpgsqlCommand("UPDATE events SET process_published_at = @now WHERE sequence = @sequence", connection, tx);
                mark.Parameters.AddWithValue("now", clock.GetUtcNow());
                mark.Parameters.AddWithValue("sequence", e.Sequence);
                await mark.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                published++;
            }
        }
        finally
        {
            // keep what Camunda already has, also when a later message failed
            await tx.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        }

        return published;
    }

    /// <summary>The process message for an event of the log.</summary>
    public static ProcessMessage Message(string eventType, Guid eventId, Guid applicationId)
    {
        var key = applicationId.ToString();
        return eventType == EventTypes.ApplicationSubmitted
            ? new ProcessMessage(ApplicationReceived, key, $"{ApplicationReceived}:{key}", TimeSpan.Zero,
                new Dictionary<string, object?> { ["applicationId"] = key })
            : new ProcessMessage(SupplementReceived, key, $"{SupplementReceived}:{eventId}", SupplementTimeToLive);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Process messages not passed on, retrying: {Reason}")]
    private static partial void LogUnavailable(ILogger logger, string reason);
}
