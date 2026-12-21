using Notifications.Api.Contracts;
using Npgsql;

namespace Notifications.Api.Data;

/// <summary>The customers' inboxes and the application events already handled.</summary>
public sealed class MessageStore(NpgsqlDataSource dataSource, TimeProvider clock)
{
    /// <summary>
    /// Records the event as handled and stores its message (if any) in one transaction. False when the event was handled
    /// before: Kafka delivers at least once, the customer is told once.
    /// </summary>
    public async Task<bool> RecordAsync(Guid eventId, Guid applicationId, string? owner, Message? message, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var tx = await connection.BeginTransactionAsync(ct).ConfigureAwait(false);
        await using (var handled = new NpgsqlCommand("""
            INSERT INTO handled_events (event_id, application_id, handled_at) VALUES (@event, @application, @now)
            ON CONFLICT (event_id) DO NOTHING
            """, connection, tx))
        {
            handled.Parameters.AddWithValue("event", eventId);
            handled.Parameters.AddWithValue("application", applicationId);
            handled.Parameters.AddWithValue("now", clock.GetUtcNow());
            if (await handled.ExecuteNonQueryAsync(ct).ConfigureAwait(false) == 0)
            {
                return false;
            }
        }

        if (message is not null)
        {
            await using var insert = new NpgsqlCommand("""
                INSERT INTO messages (id, owner, application_id, event_id, kind, subject, body, sent_at)
                VALUES (@id, @owner, @application, @event, @kind, @subject, @body, @at)
                """, connection, tx);
            insert.Parameters.AddWithValue("id", message.Id);
            insert.Parameters.AddWithValue("owner", owner ?? throw new ArgumentException("a message needs an owner", nameof(owner)));
            insert.Parameters.AddWithValue("application", applicationId);
            insert.Parameters.AddWithValue("event", eventId);
            insert.Parameters.AddWithValue("kind", message.Kind);
            insert.Parameters.AddWithValue("subject", message.Subject);
            insert.Parameters.AddWithValue("body", message.Body);
            insert.Parameters.AddWithValue("at", message.At);
            await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await tx.CommitAsync(ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>The customer's messages, newest first.</summary>
    public async Task<IReadOnlyList<Message>> ListAsync(string owner, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id, sent_at, application_id, kind, read_at IS NOT NULL, subject, body
            FROM messages WHERE owner = @owner
            ORDER BY sent_at DESC, id DESC
            """);
        command.Parameters.AddWithValue("owner", owner);
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        var messages = new List<Message>();
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            messages.Add(new Message(reader.GetGuid(0), reader.GetFieldValue<DateTimeOffset>(1), reader.GetGuid(2), reader.GetString(3),
                reader.GetBoolean(4), reader.GetString(5), reader.GetString(6)));
        }

        return messages;
    }

    /// <summary>Marks the message read or unread (both idempotent); false when it is not the customer's.</summary>
    public async Task<bool> SetReadAsync(string owner, Guid id, bool read, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand(read
            ? "UPDATE messages SET read_at = coalesce(read_at, @now) WHERE id = @id AND owner = @owner"
            : "UPDATE messages SET read_at = NULL WHERE id = @id AND owner = @owner");
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("owner", owner);
        command.Parameters.AddWithValue("now", clock.GetUtcNow());
        return await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false) == 1;
    }
}
