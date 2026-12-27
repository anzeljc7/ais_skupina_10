using Applications.Api.Data;
using Insurance.Common.Data;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Applications.Tests;

public sealed class MigrationTests(PostgresFixture database)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Scripts_are_numbered_without_gaps()
    {
        var versions = ApplicationsSchema.Scripts.Load().Select(s => s.Version).ToList();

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

        var first = new SchemaMigrator(dataSource, ApplicationsSchema.Scripts, NullLogger<SchemaMigrator>.Instance);
        await first.StartingAsync(Ct);
        await new SchemaMigrator(dataSource, ApplicationsSchema.Scripts, NullLogger<SchemaMigrator>.Instance).StartingAsync(Ct);

        Assert.True(first.Completed);
        await using var count = dataSource.CreateCommand("SELECT count(*) FROM schema_migrations");
        Assert.Equal((long)ApplicationsSchema.Scripts.Load().Count, (long)(await count.ExecuteScalarAsync(Ct))!);
        await using var tables = dataSource.CreateCommand(
            "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'public' AND table_name IN ('applications','submissions','documents','records','events')");
        Assert.Equal(5L, (long)(await tables.ExecuteScalarAsync(Ct))!);
    }

    [Fact]
    public async Task Migration_2_numbers_existing_applications_in_order_of_submission()
    {
        var name = $"m{Guid.NewGuid():N}";
        await using (var admin = NpgsqlDataSource.Create(database.ConnectionString))
        await using (var create = admin.CreateCommand($"CREATE DATABASE {name}"))
        {
            await create.ExecuteNonQueryAsync(Ct);
        }

        var connectionString = new NpgsqlConnectionStringBuilder(database.ConnectionString) { Database = name }.ConnectionString;
        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        // the database as it was after script 1, with two applications
        var first = ApplicationsSchema.Scripts.Load()[0];
        await using (var setup = dataSource.CreateCommand(first.Sql + """
            ;CREATE TABLE schema_migrations (version int PRIMARY KEY, name text NOT NULL, applied_at timestamptz NOT NULL DEFAULT now());
            INSERT INTO schema_migrations (version, name) VALUES (1, '0001_initial');
            INSERT INTO applications (id, status, created_at) VALUES
                ('00000000-0000-0000-0000-000000000002', 'V_OBRAVNAVI', '2026-01-05T10:00:00Z'),
                ('00000000-0000-0000-0000-000000000001', 'ODDANA', '2025-12-30T10:00:00Z');
            """))
        {
            await setup.ExecuteNonQueryAsync(Ct);
        }

        await new SchemaMigrator(dataSource, ApplicationsSchema.Scripts, NullLogger<SchemaMigrator>.Instance).StartingAsync(Ct);

        await using var references = dataSource.CreateCommand("SELECT reference FROM applications ORDER BY created_at");
        var numbered = new List<string>();
        await using (var reader = await references.ExecuteReaderAsync(Ct))
        {
            while (await reader.ReadAsync(Ct))
            {
                numbered.Add(reader.GetString(0));
            }
        }

        await using var next = dataSource.CreateCommand("SELECT nextval('application_reference_seq')");
        Assert.Equal(["VL-2025-0001", "VL-2026-0002"], numbered);
        Assert.Equal(3L, (long)(await next.ExecuteScalarAsync(Ct))!);
    }

    [Fact]
    public async Task Migration_4_dates_existing_applications_by_the_day_in_Slovenia()
    {
        var name = $"m{Guid.NewGuid():N}";
        await using (var admin = NpgsqlDataSource.Create(database.ConnectionString))
        await using (var create = admin.CreateCommand($"CREATE DATABASE {name}"))
        {
            await create.ExecuteNonQueryAsync(Ct);
        }

        var connectionString = new NpgsqlConnectionStringBuilder(database.ConnectionString) { Database = name }.ConnectionString;
        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        // the database as it was after script 3; at 23.30 UTC it is already the next day in Slovenia
        var before = string.Join(';', ApplicationsSchema.Scripts.Load().Take(3).Select(s => s.Sql));
        await using (var setup = dataSource.CreateCommand(before + """
            ;CREATE TABLE schema_migrations (version int PRIMARY KEY, name text NOT NULL, applied_at timestamptz NOT NULL DEFAULT now());
            INSERT INTO schema_migrations (version, name) VALUES (1, '0001_initial'), (2, '0002_customer'), (3, '0003_process_dispatch');
            INSERT INTO applications (id, status, created_at, reference) VALUES
                ('00000000-0000-0000-0000-000000000001', 'ODDANA', '2026-12-30T10:00:00Z', 'VL-2026-0001'),
                ('00000000-0000-0000-0000-000000000002', 'ODDANA', '2026-12-31T23:30:00Z', 'VL-2026-0002');
            """))
        {
            await setup.ExecuteNonQueryAsync(Ct);
        }

        await new SchemaMigrator(dataSource, ApplicationsSchema.Scripts, NullLogger<SchemaMigrator>.Instance).StartingAsync(Ct);

        await using var dates = dataSource.CreateCommand(
            "SELECT string_agg(application_date::text, ' ' ORDER BY created_at), count(customer_number) FROM applications");
        await using var row = await dates.ExecuteReaderAsync(Ct);
        await row.ReadAsync(Ct);
        Assert.Equal("2026-12-30 2027-01-01", row.GetString(0));
        Assert.Equal(0L, row.GetInt64(1));
    }
}
