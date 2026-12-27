using System.Text.Json;
using Applications.Api.Contracts;
using Applications.Api.Domain;
using Npgsql;
using NpgsqlTypes;

namespace Applications.Api.Data;

/// <summary>
/// Reads applications for their owner (the customer) and assembles the customer's view: the application row with its
/// snapshots, the documents, the event log as history and the vehicle from the latest extracted data. Another
/// customer's application is simply not found.
/// </summary>
public sealed class CustomerStore(NpgsqlDataSource dataSource)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<CustomerApplication>> ListAsync(string owner, CancellationToken ct) =>
        await ReadAsync(owner, applicationId: null, ct).ConfigureAwait(false);

    public async Task<CustomerApplication?> GetAsync(string owner, Guid applicationId, CancellationToken ct) =>
        (await ReadAsync(owner, applicationId, ct).ConfigureAwait(false)).SingleOrDefault();

    /// <summary>The document as uploaded, if the application belongs to the owner.</summary>
    public async Task<DocumentContent?> GetDocumentContentAsync(string owner, Guid applicationId, Guid documentId, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT d.content, d.media_type, d.file_name, d.sha256
            FROM documents d JOIN applications a ON a.id = d.application_id
            WHERE d.id = @doc AND d.application_id = @id AND a.owner = @owner
            """);
        command.Parameters.AddWithValue("doc", documentId);
        command.Parameters.AddWithValue("id", applicationId);
        command.Parameters.AddWithValue("owner", owner);
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await reader.ReadAsync(ct).ConfigureAwait(false)
            ? new DocumentContent(reader.GetFieldValue<byte[]>(0), reader.GetString(1), reader.GetString(2), reader.GetString(3))
            : null;
    }

    private sealed record Row(Guid Id, string Reference, DateTimeOffset CreatedAt, string? InsuranceType, int? Deductible, string Status,
        bool Reviewed, string? Supplement, string? Offer, string? Policy, string? Rejection, string? ExtractedVehicle);

    private sealed record EventRow(string Type, DateTimeOffset OccurredAt, int DocumentCount);

    private async Task<IReadOnlyList<CustomerApplication>> ReadAsync(string owner, Guid? applicationId, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        var rows = new List<Row>();
        await using (var command = new NpgsqlCommand("""
            SELECT a.id, a.reference, a.created_at, a.insurance_type, a.deductible, a.status, a.reviewed,
                   a.supplement_request::text, a.offer::text, a.policy::text, a.rejection::text,
                   (SELECT r.data -> 'vehicle' FROM records r
                    WHERE r.application_id = a.id AND r.kind = 'extraction' ORDER BY r.version DESC LIMIT 1)::text
            FROM applications a
            WHERE a.owner = @owner AND (@id::uuid IS NULL OR a.id = @id)
            ORDER BY a.created_at DESC, a.id DESC
            """, connection))
        {
            command.Parameters.AddWithValue("owner", owner);
            command.Parameters.Add(new NpgsqlParameter("id", NpgsqlDbType.Uuid) { Value = (object?)applicationId ?? DBNull.Value });
            await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                rows.Add(new Row(reader.GetGuid(0), reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2), Text(reader, 3),
                    reader.IsDBNull(4) ? null : reader.GetInt32(4), reader.GetString(5), reader.GetBoolean(6), Text(reader, 7),
                    Text(reader, 8), Text(reader, 9), Text(reader, 10), Text(reader, 11)));
            }
        }

        if (rows.Count == 0)
        {
            return [];
        }

        var ids = rows.Select(r => r.Id).ToArray();
        var documents = await ReadDocumentsAsync(connection, ids, ct).ConfigureAwait(false);
        var events = await ReadEventsAsync(connection, ids, ct).ConfigureAwait(false);
        return rows.Select(r => ToView(r, documents.GetValueOrDefault(r.Id) ?? [], events.GetValueOrDefault(r.Id) ?? [])).ToList();
    }

    private static CustomerApplication ToView(Row r, List<CustomerDocument> documents, List<EventRow> events)
    {
        var offer = Parse<OfferView>(r.Offer);
        return new CustomerApplication(
            r.Id, r.Reference, r.CreatedAt, r.InsuranceType, r.Deductible,
            Vehicle(r.ExtractedVehicle) ?? Vehicle(VehicleOf(r.Offer)) ?? VehicleSummary.Unknown,
            r.Status,
            CustomerView.ProgressAfter(r.Status, events.Select(e => e.Type)),
            r.Reviewed,
            documents,
            events.Select(e => CustomerView.HistoryText(e.Type, e.DocumentCount) is { } text ? new HistoryEntry(e.OccurredAt, text) : null)
                .OfType<HistoryEntry>().ToList(),
            r.Status == ApplicationStatus.AwaitingSupplement ? Parse<SupplementRequestView>(r.Supplement) : null,
            offer,
            Parse<PolicyView>(r.Policy),
            r.Status == ApplicationStatus.Rejected ? Parse<RejectionView>(r.Rejection) : null);
    }

    private static async Task<Dictionary<Guid, List<CustomerDocument>>> ReadDocumentsAsync(NpgsqlConnection connection, Guid[] ids,
        CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            SELECT d.application_id, d.id, s.round, d.kind, d.view, d.file_name, d.size_bytes, d.media_type
            FROM documents d JOIN submissions s ON s.id = d.submission_id
            WHERE d.application_id = ANY(@ids)
            ORDER BY s.round, d.id
            """, connection);
        command.Parameters.AddWithValue("ids", ids);
        var result = new Dictionary<Guid, List<CustomerDocument>>();
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var list = result.TryGetValue(reader.GetGuid(0), out var existing) ? existing : result[reader.GetGuid(0)] = [];
            // the stored media type of text carries a charset; the customer gets the plain type
            list.Add(new CustomerDocument(reader.GetGuid(1), reader.GetInt32(2), reader.GetString(3), Text(reader, 4), reader.GetString(5),
                reader.GetInt32(6), reader.GetString(7).Split(';')[0]));
        }

        return result;
    }

    private static async Task<Dictionary<Guid, List<EventRow>>> ReadEventsAsync(NpgsqlConnection connection, Guid[] ids, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            SELECT application_id, type, occurred_at, coalesce(jsonb_array_length(payload -> 'documentIds'), 0)
            FROM events WHERE application_id = ANY(@ids) ORDER BY sequence
            """, connection);
        command.Parameters.AddWithValue("ids", ids);
        var result = new Dictionary<Guid, List<EventRow>>();
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var list = result.TryGetValue(reader.GetGuid(0), out var existing) ? existing : result[reader.GetGuid(0)] = [];
            list.Add(new EventRow(reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2), reader.GetInt32(3)));
        }

        return result;
    }

    /// <summary>The vehicle of each application the customer knows it by (latest extracted data, else the offer), if any.</summary>
    public static async Task<IReadOnlyDictionary<Guid, VehicleSummary>> VehiclesAsync(NpgsqlConnection connection,
        NpgsqlTransaction? tx, IReadOnlyCollection<Guid> applicationIds, CancellationToken ct)
    {
        var vehicles = new Dictionary<Guid, VehicleSummary>();
        await using var command = new NpgsqlCommand("""
            SELECT a.id, a.offer::text,
                   (SELECT r.data -> 'vehicle' FROM records r
                    WHERE r.application_id = a.id AND r.kind = 'extraction' ORDER BY r.version DESC LIMIT 1)::text
            FROM applications a WHERE a.id = ANY(@ids)
            """, connection, tx);
        command.Parameters.AddWithValue("ids", applicationIds.ToArray());
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            if ((Vehicle(Text(reader, 2)) ?? Vehicle(VehicleOf(Text(reader, 1)))) is { } vehicle)
            {
                vehicles[reader.GetGuid(0)] = vehicle;
            }
        }

        return vehicles;
    }

    private static string? Text(NpgsqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private static T? Parse<T>(string? json) where T : class => json is null ? null : JsonSerializer.Deserialize<T>(json, Json);

    /// <summary>The vehicle the process reported with the offer (the offer snapshot keeps it next to the offer).</summary>
    private static string? VehicleOf(string? offerJson)
    {
        if (offerJson is null)
        {
            return null;
        }

        using var json = JsonDocument.Parse(offerJson);
        return json.RootElement.TryGetProperty("vehicle", out var vehicle) ? vehicle.GetRawText() : null;
    }

    /// <summary>make, model and registration from a vehicle object; null when there is none or it names nothing.</summary>
    private static VehicleSummary? Vehicle(string? json)
    {
        if (json is null)
        {
            return null;
        }

        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        string Field(string name) => document.RootElement.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()!
            : "";

        var vehicle = new VehicleSummary(Field("make"), Field("model"), Field("registration"));
        return vehicle.Make.Length == 0 && vehicle.Registration.Length == 0 ? null : vehicle;
    }
}
