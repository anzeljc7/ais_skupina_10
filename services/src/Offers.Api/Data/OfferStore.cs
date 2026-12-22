using System.Globalization;
using System.Text.Json;
using Insurance.Common;
using Npgsql;
using NpgsqlTypes;
using Offers.Api.Contracts;

namespace Offers.Api.Data;

public enum AcceptOutcome
{
    Accepted,

    /// <summary>The same offer was already accepted (a retried request); nothing changed.</summary>
    AlreadyAccepted,
    NotFound,
    WrongNumber,
    NotOpen,
    Expired,
}

/// <summary>A new offer as composed and checked by the endpoint.</summary>
public sealed record NewOffer(
    Guid ApplicationId,
    string? Owner,
    string InsuranceType,
    int? Deductible,
    decimal Mtpl,
    decimal Casco,
    decimal Total,
    string Tariff,
    string RulesVersion,
    IReadOnlyList<string> Considered,
    string Justification,
    string JustificationSource,
    string? RejectedJustification,
    PremiumRecord Premium,
    CustomerInfo? Customer,
    VehicleInfo? Vehicle,
    bool Reviewed);

/// <summary>Offers in PostgreSQL: one per application, numbered PON-yyyy-nnnn.</summary>
public sealed class OfferStore(NpgsqlDataSource dataSource, TimeProvider clock)
{
    public const string Open = "PONUDBA";
    public const string AcceptedStatus = "SPREJETA";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private const string Columns = """
        number, application_id, owner, status, insurance_type, deductible, mtpl, casco, total, valid_until, tariff, rules_version,
        considered::text, justification, justification_source, vehicle::text, reviewed, created_at, accepted_at, customer::text
        """;

    /// <summary>
    /// Today in Slovenia: the offer is valid through its last day there; the process timer (I_potek) fires at the start of
    /// the next day in Europe/Ljubljana, so an acceptance the offer allows still finds the process waiting.
    /// </summary>
    public DateOnly Today => SlovenianFormat.Day(clock.GetUtcNow());

    /// <summary>Creates the application's offer; if it already has one, returns that one (created: false).</summary>
    public async Task<(OfferResponse Offer, bool Created)> CreateAsync(NewOffer offer, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var tx = await connection.BeginTransactionAsync(ct).ConfigureAwait(false);
        // one offer per application, also under concurrent retries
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
        await using (var next = new NpgsqlCommand("SELECT nextval('offer_number_seq')", connection, tx))
        {
            sequence = (long)(await next.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
        }

        var number = $"PON-{now.UtcDateTime.Year}-{sequence.ToString("D4", CultureInfo.InvariantCulture)}";
        await using (var insert = new NpgsqlCommand("""
            INSERT INTO offers (number, application_id, owner, status, created_at, valid_until, insurance_type, deductible, mtpl, casco, total,
                                tariff, rules_version, considered, justification, justification_source, rejected_justification, premium,
                                customer, vehicle, reviewed)
            VALUES (@number, @application, @owner, @status, @now, @validUntil, @type, @deductible, @mtpl, @casco, @total,
                    @tariff, @rules, @considered, @justification, @source, @rejected, @premium, @customer, @vehicle, @reviewed)
            """, connection, tx))
        {
            var p = insert.Parameters;
            p.AddWithValue("number", number);
            p.AddWithValue("application", offer.ApplicationId);
            p.Add(new NpgsqlParameter("owner", NpgsqlDbType.Text) { Value = (object?)offer.Owner ?? DBNull.Value });
            p.AddWithValue("status", Open);
            p.AddWithValue("now", now);
            p.AddWithValue("validUntil", SlovenianFormat.Day(now).AddDays(Domain.OfferComposer.ValidityDays));
            p.AddWithValue("type", offer.InsuranceType);
            p.Add(new NpgsqlParameter("deductible", NpgsqlDbType.Integer) { Value = (object?)offer.Deductible ?? DBNull.Value });
            p.AddWithValue("mtpl", offer.Mtpl);
            p.AddWithValue("casco", offer.Casco);
            p.AddWithValue("total", offer.Total);
            p.AddWithValue("tariff", offer.Tariff);
            p.AddWithValue("rules", offer.RulesVersion);
            p.Add(Jsonb("considered", offer.Considered));
            p.AddWithValue("justification", offer.Justification);
            p.AddWithValue("source", offer.JustificationSource);
            p.Add(new NpgsqlParameter("rejected", NpgsqlDbType.Text) { Value = (object?)offer.RejectedJustification ?? DBNull.Value });
            p.Add(Jsonb("premium", offer.Premium));
            p.Add(Jsonb("customer", offer.Customer));
            p.Add(Jsonb("vehicle", offer.Vehicle));
            p.AddWithValue("reviewed", offer.Reviewed);
            await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        var created = (await ReadAsync(connection, tx, "number = @number", p => p.AddWithValue("number", number), ct).ConfigureAwait(false))!;
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return (created, true);
    }

    public async Task<OfferResponse?> GetAsync(string number, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        return await ReadAsync(connection, null, "number = @number", p => p.AddWithValue("number", number), ct).ConfigureAwait(false);
    }

    /// <summary>The offer of the customer's application, or null.</summary>
    public async Task<OfferResponse?> GetForCustomerAsync(string owner, Guid applicationId, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        return await ReadAsync(connection, null, "application_id = @id AND owner = @owner", p =>
        {
            p.AddWithValue("id", applicationId);
            p.AddWithValue("owner", owner);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// The customer accepts the offer of the application. The row stays locked while <paramref name="publish"/> tells the
    /// process; if that fails, nothing changes and the exception propagates.
    /// </summary>
    public async Task<(AcceptOutcome Outcome, OfferResponse? Offer)> AcceptAsync(string? owner, Guid applicationId, string offerNumber,
        Func<OfferResponse, CancellationToken, Task> publish, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var tx = await connection.BeginTransactionAsync(ct).ConfigureAwait(false);
        // owner null: the internal route, which does not check the owner
        var found = await ReadAsync(connection, tx, owner is null ? "application_id = @id FOR UPDATE" : "application_id = @id AND owner = @owner FOR UPDATE", p =>
        {
            p.AddWithValue("id", applicationId);
            if (owner is not null)
            {
                p.AddWithValue("owner", owner);
            }
        }, ct).ConfigureAwait(false);
        if (found is not { } offer)
        {
            return (AcceptOutcome.NotFound, null);
        }

        if (offer.Number != offerNumber)
        {
            return (AcceptOutcome.WrongNumber, offer);
        }

        if (offer.Status == AcceptedStatus)
        {
            return (AcceptOutcome.AlreadyAccepted, offer);
        }

        if (offer.Status != Open)
        {
            return (AcceptOutcome.NotOpen, offer);
        }

        if (Today > offer.ValidUntil)
        {
            return (AcceptOutcome.Expired, offer);
        }

        await publish(offer, ct).ConfigureAwait(false);
        var now = clock.GetUtcNow();
        await using (var update = new NpgsqlCommand("UPDATE offers SET status = @status, accepted_at = @now WHERE number = @number", connection, tx))
        {
            update.Parameters.AddWithValue("status", AcceptedStatus);
            update.Parameters.AddWithValue("now", now);
            update.Parameters.AddWithValue("number", offer.Number);
            await update.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await tx.CommitAsync(ct).ConfigureAwait(false);
        return (AcceptOutcome.Accepted, offer with { Status = AcceptedStatus, AcceptedAt = now });
    }

    private static async Task<OfferResponse?> ReadAsync(NpgsqlConnection connection, NpgsqlTransaction? tx,
        string where, Action<NpgsqlParameterCollection> parameters, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand($"SELECT {Columns} FROM offers WHERE {where}", connection, tx);
        parameters(command.Parameters);
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            return null;
        }

        return new OfferResponse(
            reader.GetString(0), reader.GetGuid(1), Text(reader, 2), reader.GetString(3), reader.GetString(4),
            reader.IsDBNull(5) ? null : reader.GetInt32(5),
            Money(reader.GetDecimal(6)), Money(reader.GetDecimal(7)), Money(reader.GetDecimal(8)),
            reader.GetFieldValue<DateOnly>(9), reader.GetString(10), reader.GetString(11),
            JsonSerializer.Deserialize<List<string>>(reader.GetString(12), Json)!, reader.GetString(13), reader.GetString(14),
            Text(reader, 15) is { } vehicle ? JsonSerializer.Deserialize<VehicleInfo>(vehicle, Json) : null,
            reader.GetBoolean(16), reader.GetFieldValue<DateTimeOffset>(17),
            reader.IsDBNull(18) ? null : reader.GetFieldValue<DateTimeOffset>(18),
            Text(reader, 19) is { } customer ? JsonSerializer.Deserialize<CustomerInfo>(customer, Json) : null);
    }

    private static string? Text(NpgsqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private static string Money(decimal amount) => amount.ToString("F2", CultureInfo.InvariantCulture);

    private static NpgsqlParameter Jsonb(string name, object? value) =>
        new(name, NpgsqlDbType.Jsonb) { Value = value is null ? DBNull.Value : JsonSerializer.Serialize(value, Json) };
}
