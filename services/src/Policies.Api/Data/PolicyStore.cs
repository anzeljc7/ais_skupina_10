using System.Globalization;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Policies.Api.Contracts;

namespace Policies.Api.Data;

/// <summary>Policies in PostgreSQL: one per application and accepted offer, numbered POL-yyyy-nnnn.</summary>
public sealed class PolicyStore(NpgsqlDataSource dataSource, TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private const string Columns = """
        number, application_id, offer_number, owner, valid_from, valid_to, insurance_type, deductible, mtpl, casco, total, tariff,
        customer::text, vehicle::text, issued_at
        """;

    public static string FileName(string number) => $"polica-{number}.pdf";

    /// <summary>
    /// Valid from the day after issue for one year: from 0.00 on the next day until 24.00 on the issue date a year later
    /// (issued 28. 2. 2028: 29. 2. 2028 to 28. 2. 2029).
    /// </summary>
    public static (DateOnly From, DateOnly To) Period(DateTimeOffset issuedAt)
    {
        var issued = DateOnly.FromDateTime(issuedAt.UtcDateTime);
        return (issued.AddDays(1), issued.AddYears(1));
    }

    /// <summary>The application's policy if it already has one.</summary>
    public async Task<PolicyResponse?> FindByApplicationAsync(Guid applicationId, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        return await ReadAsync(connection, null, "application_id = @id", p => p.AddWithValue("id", applicationId), ct).ConfigureAwait(false);
    }

    /// <summary>Issues the policy for the accepted offer; if the application already has one, returns it (created: false).</summary>
    public async Task<(PolicyResponse Policy, bool Created)> IssueAsync(AcceptedOffer offer, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var tx = await connection.BeginTransactionAsync(ct).ConfigureAwait(false);
        await using (var lockApplication = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtextextended(@id::text, 0))", connection, tx))
        {
            lockApplication.Parameters.AddWithValue("id", offer.ApplicationId);
            await lockApplication.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        if (await ReadAsync(connection, tx, "application_id = @id", p => p.AddWithValue("id", offer.ApplicationId), ct).ConfigureAwait(false)
            is { } existing)
        {
            return (existing, false);
        }

        var now = clock.GetUtcNow();
        long sequence;
        await using (var next = new NpgsqlCommand("SELECT nextval('policy_number_seq')", connection, tx))
        {
            sequence = (long)(await next.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
        }

        var number = $"POL-{now.UtcDateTime.Year}-{sequence.ToString("D4", CultureInfo.InvariantCulture)}";
        var (from, to) = Period(now);
        await using (var insert = new NpgsqlCommand("""
            INSERT INTO policies (number, application_id, offer_number, owner, issued_at, valid_from, valid_to, insurance_type, deductible,
                                  mtpl, casco, total, tariff, customer, vehicle)
            VALUES (@number, @application, @offer, @owner, @now, @from, @to, @type, @deductible, @mtpl, @casco, @total, @tariff, @customer, @vehicle)
            """, connection, tx))
        {
            var p = insert.Parameters;
            p.AddWithValue("number", number);
            p.AddWithValue("application", offer.ApplicationId);
            p.AddWithValue("offer", offer.Number);
            p.Add(new NpgsqlParameter("owner", NpgsqlDbType.Text) { Value = (object?)offer.Owner ?? DBNull.Value });
            p.AddWithValue("now", now);
            p.AddWithValue("from", from);
            p.AddWithValue("to", to);
            p.AddWithValue("type", offer.InsuranceType);
            p.Add(new NpgsqlParameter("deductible", NpgsqlDbType.Integer) { Value = (object?)offer.Deductible ?? DBNull.Value });
            p.AddWithValue("mtpl", decimal.Parse(offer.Mtpl, CultureInfo.InvariantCulture));
            p.AddWithValue("casco", decimal.Parse(offer.Casco, CultureInfo.InvariantCulture));
            p.AddWithValue("total", decimal.Parse(offer.Total, CultureInfo.InvariantCulture));
            p.AddWithValue("tariff", offer.Tariff);
            p.Add(Jsonb("customer", offer.Customer));
            p.Add(Jsonb("vehicle", offer.Vehicle));
            await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        var created = (await ReadAsync(connection, tx, "number = @number", p => p.AddWithValue("number", number), ct).ConfigureAwait(false))!;
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return (created, true);
    }

    public async Task<PolicyResponse?> GetAsync(string number, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        return await ReadAsync(connection, null, "number = @number", p => p.AddWithValue("number", number), ct).ConfigureAwait(false);
    }

    /// <summary>The policy of the customer's application, or null.</summary>
    public async Task<PolicyResponse?> GetForCustomerAsync(string owner, Guid applicationId, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        return await ReadAsync(connection, null, "application_id = @id AND owner = @owner", p =>
        {
            p.AddWithValue("id", applicationId);
            p.AddWithValue("owner", owner);
        }, ct).ConfigureAwait(false);
    }

    private static async Task<PolicyResponse?> ReadAsync(NpgsqlConnection connection, NpgsqlTransaction? tx, string where,
        Action<NpgsqlParameterCollection> parameters, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand($"SELECT {Columns} FROM policies WHERE {where}", connection, tx);
        parameters(command.Parameters);
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            return null;
        }

        var number = reader.GetString(0);
        return new PolicyResponse(number, reader.GetGuid(1), reader.GetString(2), Text(reader, 3),
            reader.GetFieldValue<DateOnly>(4), reader.GetFieldValue<DateOnly>(5), FileName(number), reader.GetString(6),
            reader.IsDBNull(7) ? null : reader.GetInt32(7), Money(reader.GetDecimal(8)), Money(reader.GetDecimal(9)), Money(reader.GetDecimal(10)),
            reader.GetString(11),
            Text(reader, 12) is { } customer ? JsonSerializer.Deserialize<PartyInfo>(customer, Json) : null,
            Text(reader, 13) is { } vehicle ? JsonSerializer.Deserialize<VehicleInfo>(vehicle, Json) : null,
            reader.GetFieldValue<DateTimeOffset>(14));
    }

    private static string? Text(NpgsqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private static string Money(decimal amount) => amount.ToString("F2", CultureInfo.InvariantCulture);

    private static NpgsqlParameter Jsonb(string name, object? value) =>
        new(name, NpgsqlDbType.Jsonb) { Value = value is null ? DBNull.Value : JsonSerializer.Serialize(value, Json) };
}
