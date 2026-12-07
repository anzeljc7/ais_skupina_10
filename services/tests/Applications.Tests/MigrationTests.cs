using Applications.Api.Data;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Applications.Tests;

public sealed class MigrationTests(PostgresFixture database)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Scripts_are_numbered_without_gaps()
    {
        var versions = SchemaMigrator.Scripts().Select(s => s.Version).ToList();

        Assert.Equal(Enumerable.Range(1, versions.Count), versions);
    }

    [Fact]
    public async Task Migrations_apply_once_and_a_second_run_changes_nothing()
    {
        // a fresh database in the same container, so the result does not depend on the other tests
        var name = $"m{Guid.NewGuid():N}";
        await using (var admin = NpgsqlDataSource.Create(database.ConnectionString))
        await using (var create = admin.CreateCommand($"CREATE DATABASE {name}"))
        {
            await create.ExecuteNonQueryAsync(Ct);
        }

        var connectionString = new NpgsqlConnectionStringBuilder(database.ConnectionString) { Database = name }.ConnectionString;
        await using var dataSource = NpgsqlDataSource.Create(connectionString);

        var first = new SchemaMigrator(dataSource, NullLogger<SchemaMigrator>.Instance);
        await first.StartingAsync(Ct);
        await new SchemaMigrator(dataSource, NullLogger<SchemaMigrator>.Instance).StartingAsync(Ct);

        Assert.True(first.Completed);
        await using var count = dataSource.CreateCommand("SELECT count(*) FROM schema_migrations");
        Assert.Equal((long)SchemaMigrator.Scripts().Count, (long)(await count.ExecuteScalarAsync(Ct))!);
        await using var tables = dataSource.CreateCommand(
            "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'public' AND table_name IN ('applications','submissions','documents','records','events')");
        Assert.Equal(5L, (long)(await tables.ExecuteScalarAsync(Ct))!);
    }
}
