using System.Text.Json;
using Applications.Api.Contracts;
using Applications.Api.Domain;
using Npgsql;
using NpgsqlTypes;

namespace Applications.Api.Data;

/// <summary>
/// Append-only, versioned records written by agents (extracted data, vehicle assessment). Writing the same content as the
/// current version is a no-op, so a retried tool call does not create a duplicate version or event.
/// </summary>
public sealed class RecordStore(NpgsqlDataSource dataSource, TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Null if the application does not exist.</summary>
    public async Task<RecordWriteResponse?> WriteAsync<T>(Guid applicationId, string kind, T data, string eventType,
        Func<T, int, string, object> eventPayload, string actor, CancellationToken ct)
    {
        // the typed record is serialised again, so whitespace and property order of the request do not create new versions
        var json = JsonSerializer.Serialize(data, Json);
        var sha = Hashing.Sha256(json);

        await using var connection = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var tx = await connection.BeginTransactionAsync(ct).ConfigureAwait(false);
        await using (var lockRow = new NpgsqlCommand("SELECT 1 FROM applications WHERE id = @id FOR UPDATE", connection, tx))
        {
            lockRow.Parameters.AddWithValue("id", applicationId);
            if (await lockRow.ExecuteScalarAsync(ct).ConfigureAwait(false) is null)
            {
                return null;
            }
        }

        await using (var latest = new NpgsqlCommand("""
            SELECT version, sha256, created_at FROM records WHERE application_id = @id AND kind = @kind ORDER BY version DESC LIMIT 1
            """, connection, tx))
        {
            latest.Parameters.AddWithValue("id", applicationId);
            latest.Parameters.AddWithValue("kind", kind);
            await using var reader = await latest.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (await reader.ReadAsync(ct).ConfigureAwait(false) && reader.GetString(1) == sha)
            {
                return new RecordWriteResponse(reader.GetInt32(0), Changed: false, reader.GetFieldValue<DateTimeOffset>(2));
            }
        }

        var now = clock.GetUtcNow();
        int version;
        await using (var insert = new NpgsqlCommand("""
            INSERT INTO records (id, application_id, kind, version, data, sha256, actor, created_at)
            SELECT @rid, @id, @kind, coalesce(max(version), 0) + 1, @data, @sha, @actor, @now
            FROM records WHERE application_id = @id AND kind = @kind
            RETURNING version
            """, connection, tx))
        {
            insert.Parameters.AddWithValue("rid", Guid.CreateVersion7());
            insert.Parameters.AddWithValue("id", applicationId);
            insert.Parameters.AddWithValue("kind", kind);
            insert.Parameters.Add(new NpgsqlParameter("data", NpgsqlDbType.Jsonb) { Value = json });
            insert.Parameters.AddWithValue("sha", sha);
            insert.Parameters.AddWithValue("actor", actor);
            insert.Parameters.AddWithValue("now", now);
            version = (int)(await insert.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
        }

        await ApplicationStore.AppendEventAsync(connection, tx, applicationId, eventType, actor, eventPayload(data, version, sha), now, ct)
            .ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return new RecordWriteResponse(version, Changed: true, now);
    }

    /// <summary>The given or latest version; ApplicationFound is false if the application does not exist.</summary>
    public async Task<(bool ApplicationFound, RecordResponse? Record)> ReadAsync(Guid applicationId, string kind, int? version,
        CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using (var exists = new NpgsqlCommand("SELECT 1 FROM applications WHERE id = @id", connection))
        {
            exists.Parameters.AddWithValue("id", applicationId);
            if (await exists.ExecuteScalarAsync(ct).ConfigureAwait(false) is null)
            {
                return (false, null);
            }
        }

        await using var command = new NpgsqlCommand("""
            SELECT version, created_at, actor, data::text FROM records
            WHERE application_id = @id AND kind = @kind AND (@version::int IS NULL OR version = @version)
            ORDER BY version DESC LIMIT 1
            """, connection);
        command.Parameters.AddWithValue("id", applicationId);
        command.Parameters.AddWithValue("kind", kind);
        command.Parameters.Add(new NpgsqlParameter("version", NpgsqlDbType.Integer) { Value = (object?)version ?? DBNull.Value });
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            return (true, null);
        }

        using var data = JsonDocument.Parse(reader.GetString(3));
        return (true, new RecordResponse(reader.GetInt32(0), reader.GetFieldValue<DateTimeOffset>(1), reader.GetString(2),
            data.RootElement.Clone()));
    }
}
