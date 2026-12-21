using System.Text.Json;
using Applications.Api.Domain;
using Npgsql;
using NpgsqlTypes;

namespace Applications.Api.Data;

public enum MilestoneOutcome
{
    Changed,

    /// <summary>The milestone was already recorded (a retried connector); nothing changed.</summary>
    Unchanged,
    NotFound,

    /// <summary>The milestone is not allowed in the application's status.</summary>
    Conflict,
}

public sealed record MilestoneResult(MilestoneOutcome Outcome, string? Status, string? Detail = null);

/// <summary>What a milestone needs to know about the application to decide.</summary>
public sealed record MilestoneState(string Status, int? SupplementRound, string? OfferNumber, string? PolicyNumber, string? LastEvent);

/// <summary>The snapshot column a milestone writes (a fixed set, never from input).</summary>
public enum SnapshotColumn
{
    None,
    SupplementRequest,
    Offer,
    Policy,
    Rejection,
}

/// <summary>
/// One milestone: allowed in the statuses <paramref name="From"/>, moves to <paramref name="To"/> (null keeps the status),
/// recognizes its own repetition, may add a further precondition (<paramref name="Check"/> returns why not) and writes
/// its snapshot and event.
/// </summary>
public sealed record Milestone(
    string EventType,
    IReadOnlySet<string> From,
    string? To,
    Func<MilestoneState, bool> IsRepeat,
    object Payload,
    SnapshotColumn Column = SnapshotColumn.None,
    object? Snapshot = null,
    bool Reviewed = false,
    Func<MilestoneState, string?>? Check = null);

/// <summary>
/// Records the process milestones the customer sees. The application row is locked, the transition checked, and the
/// status, the snapshot and the event are written in one transaction.
/// </summary>
public sealed class MilestoneStore(NpgsqlDataSource dataSource, TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public DateTimeOffset Now => clock.GetUtcNow();

    public async Task<MilestoneResult> ApplyAsync(Guid applicationId, Milestone milestone, string actor, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var tx = await connection.BeginTransactionAsync(ct).ConfigureAwait(false);

        MilestoneState state;
        await using (var select = new NpgsqlCommand("""
            SELECT a.status, (a.supplement_request ->> 'round')::int, a.offer ->> 'number', a.policy ->> 'number',
                   (SELECT e.type FROM events e WHERE e.application_id = a.id ORDER BY e.sequence DESC LIMIT 1)
            FROM applications a WHERE a.id = @id FOR UPDATE OF a
            """, connection, tx))
        {
            select.Parameters.AddWithValue("id", applicationId);
            await using var reader = await select.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                return new MilestoneResult(MilestoneOutcome.NotFound, null);
            }

            state = new MilestoneState(reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetInt32(1), Text(reader, 2), Text(reader, 3),
                Text(reader, 4));
        }

        if (milestone.IsRepeat(state))
        {
            return new MilestoneResult(MilestoneOutcome.Unchanged, state.Status);
        }

        if (!milestone.From.Contains(state.Status))
        {
            return new MilestoneResult(MilestoneOutcome.Conflict, state.Status,
                $"{milestone.EventType} is not allowed in status {state.Status} (allowed in {string.Join(", ", milestone.From)}).");
        }

        if (milestone.Check?.Invoke(state) is { } reason)
        {
            return new MilestoneResult(MilestoneOutcome.Conflict, state.Status, reason);
        }

        var status = milestone.To ?? state.Status;
        var column = milestone.Column switch
        {
            SnapshotColumn.SupplementRequest => "supplement_request",
            SnapshotColumn.Offer => "offer",
            SnapshotColumn.Policy => "policy",
            SnapshotColumn.Rejection => "rejection",
            _ => null,
        };
        await using (var update = new NpgsqlCommand($"""
            UPDATE applications SET status = @status, reviewed = reviewed OR @reviewed{(column is null ? "" : $", {column} = @snapshot")}
            WHERE id = @id
            """, connection, tx))
        {
            update.Parameters.AddWithValue("id", applicationId);
            update.Parameters.AddWithValue("status", status);
            update.Parameters.AddWithValue("reviewed", milestone.Reviewed);
            if (column is not null)
            {
                update.Parameters.Add(new NpgsqlParameter("snapshot", NpgsqlDbType.Jsonb) { Value = JsonSerializer.Serialize(milestone.Snapshot, Json) });
            }

            await update.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await ApplicationStore.AppendEventAsync(connection, tx, applicationId, milestone.EventType, actor, milestone.Payload, clock.GetUtcNow(), ct)
            .ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return new MilestoneResult(MilestoneOutcome.Changed, status);
    }

    private static string? Text(NpgsqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
}
