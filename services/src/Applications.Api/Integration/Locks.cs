using Npgsql;

namespace Applications.Api.Integration;

/// <summary>
/// Session-level advisory locks: each dispatcher runs once at a time, also with several instances of the service,
/// without a transaction around its calls and without locking event rows (new submissions and the other dispatcher
/// use them). The lock ends when it is disposed, or with the connection.
/// </summary>
internal static class Locks
{
    /// <summary>The lock, or null when another dispatcher holds it.</summary>
    public static async Task<IAsyncDisposable?> TryAsync(NpgsqlConnection connection, long key, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("SELECT pg_try_advisory_lock(@key)", connection);
        command.Parameters.AddWithValue("key", key);
        return (bool)(await command.ExecuteScalarAsync(ct).ConfigureAwait(false))! ? new Held(connection, key) : null;
    }

    private sealed class Held(NpgsqlConnection connection, long key) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try
            {
                await using var command = new NpgsqlCommand("SELECT pg_advisory_unlock(@key)", connection);
                command.Parameters.AddWithValue("key", key);
                await command.ExecuteScalarAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (NpgsqlException)
            {
                // the connection is gone, and its locks with it
            }
        }
    }
}
