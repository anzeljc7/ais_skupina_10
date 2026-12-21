using System.Globalization;
using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Insurance.Common.Data;

/// <summary>
/// The SQL scripts of one service: embedded resources named NNNN_description.sql under a prefix, ordered by NNNN.
/// The lock key keeps two instances of the same service from migrating at once.
/// </summary>
public sealed record MigrationScripts(Assembly Assembly, string ResourcePrefix, long LockKey)
{
    public IReadOnlyList<(int Version, string Name, string Sql)> Load() =>
        Assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal) && n.EndsWith(".sql", StringComparison.Ordinal))
            .Select(n =>
            {
                var name = n[ResourcePrefix.Length..^".sql".Length];
                var version = int.Parse(name.AsSpan(0, name.IndexOf('_', StringComparison.Ordinal)), CultureInfo.InvariantCulture);
                return (version, name, Read(n));
            })
            .OrderBy(s => s.version)
            .ToList();

    private string Read(string resource)
    {
        using var stream = Assembly.GetManifestResourceStream(resource)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

/// <summary>
/// Applies the service's SQL scripts in order, each once, recorded in schema_migrations. Runs when the host starts
/// (before it serves requests); an advisory lock keeps two instances from racing. Never edit an applied script.
/// </summary>
public sealed partial class SchemaMigrator(NpgsqlDataSource dataSource, MigrationScripts scripts, ILogger<SchemaMigrator> logger)
    : IHostedLifecycleService
{
    /// <summary>Set once all migrations are applied; the readiness check waits for it.</summary>
    public bool Completed { get; private set; }

    public async Task StartingAsync(CancellationToken cancellationToken)
    {
        var all = scripts.Load();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await ExecuteAsync(connection, transaction, "SELECT pg_advisory_xact_lock(@key)", cancellationToken,
            new NpgsqlParameter("key", scripts.LockKey)).ConfigureAwait(false);
        await ExecuteAsync(connection, transaction, """
            CREATE TABLE IF NOT EXISTS schema_migrations (
                version    int PRIMARY KEY,
                name       text NOT NULL,
                applied_at timestamptz NOT NULL DEFAULT now())
            """, cancellationToken).ConfigureAwait(false);

        var applied = new HashSet<int>();
        await using (var command = new NpgsqlCommand("SELECT version FROM schema_migrations", connection, transaction))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                applied.Add(reader.GetInt32(0));
            }
        }

        foreach (var (version, name, sql) in all.Where(s => !applied.Contains(s.Version)))
        {
            await ExecuteAsync(connection, transaction, sql, cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, transaction, "INSERT INTO schema_migrations (version, name) VALUES (@version, @name)",
                cancellationToken, new NpgsqlParameter("version", version), new NpgsqlParameter("name", name)).ConfigureAwait(false);
            LogApplied(name);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        Completed = true;
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static async Task ExecuteAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql,
        CancellationToken cancellationToken, params NpgsqlParameter[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddRange(parameters);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Applied schema migration {Name}")]
    private partial void LogApplied(string name);
}

public static class DatabaseServiceCollectionExtensions
{
    /// <summary>
    /// PostgreSQL for a service: the data source from connection string <paramref name="connectionName"/> (read lazily,
    /// so test configuration applies), the migrations at startup and a readiness check that waits for them.
    /// </summary>
    public static IServiceCollection AddServiceDatabase(this IServiceCollection services, string connectionName, MigrationScripts scripts)
    {
        services.AddSingleton(sp => NpgsqlDataSource.Create(
            sp.GetRequiredService<IConfiguration>().GetConnectionString(connectionName)
            ?? throw new InvalidOperationException(
                $"Connection string '{connectionName}' is not configured (ConnectionStrings__{connectionName}).")));
        services.AddSingleton(scripts);
        services.AddSingleton<SchemaMigrator>();
        services.AddHostedService(sp => sp.GetRequiredService<SchemaMigrator>());
        services.AddHealthChecks().AddCheck<Health.DatabaseHealthCheck>("database");
        return services;
    }
}
