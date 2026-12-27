using System.Text.Json;
using Applications.Api.Contracts;
using Applications.Api.Domain;
using Insurance.Common;
using Npgsql;
using NpgsqlTypes;

namespace Applications.Api.Data;

public enum SubmitOutcome
{
    Created,
    Replayed,
    Conflict,
    NotFound,

    /// <summary>The customer may supplement only an application that waits for a supplement (CAKA_DOPOLNITEV).</summary>
    NotAwaitingSupplement,

    /// <summary>The deadline of the supplement request has passed; the process closes the application (E_zaprta).</summary>
    SupplementDeadlinePassed,
}

public sealed record SubmitResult(SubmitOutcome Outcome, Guid ApplicationId);

/// <summary>
/// Who submits. Owner is the customer (subject of the token) on the customer route, null on the internal one; Number is
/// the customer's number at the insurer, null for a new customer.
/// </summary>
public sealed record Applicant(string? Owner, string? Number);

public sealed record DocumentContent(byte[] Content, string MediaType, string FileName, string Sha256);

/// <summary>
/// Data access with plain SQL. Every change to an application and the event describing it are written in one
/// transaction (the events table doubles as the outbox for a later Kafka dispatcher).
/// </summary>
public sealed class ApplicationStore(NpgsqlDataSource dataSource, TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// A new application. A replayed key returns the existing application only to the same owner with the same content.
    /// Without an application date it is today in Slovenia; only a test application (internal route) states another one.
    /// </summary>
    public async Task<SubmitResult> SubmitAsync(string idempotencyKey, string? externalReference, Cover? cover, Applicant applicant,
        DateOnly? applicationDate, IReadOnlyList<UploadedDocument> documents, string actor, CancellationToken ct)
    {
        var owner = applicant.Owner;
        // on the customer route the number is not content of the submission: it may be assigned between two attempts
        var fingerprint = Hashing.Submission(documents, externalReference, cover, owner is null ? applicant.Number : null, applicationDate);
        var replay = await FindSubmissionAsync(idempotencyKey, ct).ConfigureAwait(false);
        if (replay is not null)
        {
            return Replay(replay.Value, fingerprint, applicationId: null, owner);
        }

        var applicationId = Guid.CreateVersion7();
        try
        {
            await using var connection = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
            await using var tx = await connection.BeginTransactionAsync(ct).ConfigureAwait(false);
            var now = clock.GetUtcNow();
            long number;
            await using (var next = new NpgsqlCommand("SELECT nextval('application_reference_seq')", connection, tx))
            {
                number = (long)(await next.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
            }

            var reference = $"VL-{now.UtcDateTime.Year}-{number.ToString("D4", System.Globalization.CultureInfo.InvariantCulture)}";
            await using (var insert = new NpgsqlCommand("""
                INSERT INTO applications (id, external_reference, status, created_at, owner, reference, insurance_type, deductible,
                                          customer_number, application_date)
                VALUES (@id, @ref, @status, @now, @owner, @reference, @type, @deductible, @customer, @date)
                """, connection, tx))
            {
                insert.Parameters.AddWithValue("id", applicationId);
                insert.Parameters.Add(new NpgsqlParameter("ref", NpgsqlDbType.Text) { Value = (object?)externalReference ?? DBNull.Value });
                insert.Parameters.AddWithValue("status", ApplicationStatus.Submitted);
                insert.Parameters.AddWithValue("now", now);
                insert.Parameters.Add(new NpgsqlParameter("owner", NpgsqlDbType.Text) { Value = (object?)owner ?? DBNull.Value });
                insert.Parameters.AddWithValue("reference", reference);
                insert.Parameters.Add(new NpgsqlParameter("type", NpgsqlDbType.Text) { Value = (object?)cover?.InsuranceType ?? DBNull.Value });
                insert.Parameters.Add(new NpgsqlParameter("deductible", NpgsqlDbType.Integer) { Value = (object?)cover?.Deductible ?? DBNull.Value });
                insert.Parameters.Add(new NpgsqlParameter("customer", NpgsqlDbType.Text) { Value = (object?)applicant.Number ?? DBNull.Value });
                insert.Parameters.AddWithValue("date", applicationDate ?? SlovenianFormat.Day(now));
                await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            var documentIds = await InsertSubmissionAsync(connection, tx, applicationId, 0, idempotencyKey, fingerprint, documents, now, ct)
                .ConfigureAwait(false);
            await AppendEventAsync(connection, tx, applicationId, EventTypes.ApplicationSubmitted, actor,
                new { round = 0, documentIds, externalReference, reference, insuranceType = cover?.InsuranceType, deductible = cover?.Deductible },
                now, ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
            return new SubmitResult(SubmitOutcome.Created, applicationId);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            // a concurrent request with the same idempotency key won the race
            var winner = await FindSubmissionAsync(idempotencyKey, ct).ConfigureAwait(false) ?? throw new InvalidOperationException(
                "unique violation without an existing submission", e);
            return Replay(winner, fingerprint, applicationId: null, owner);
        }
    }

    /// <summary>
    /// The customer's next round of documents. With an owner (customer route) another customer's application is not
    /// found; without one (internal route) any application is.
    /// </summary>
    public async Task<SubmitResult> AddSupplementAsync(Guid applicationId, string idempotencyKey,
        IReadOnlyList<UploadedDocument> documents, string actor, string? owner, CancellationToken ct)
    {
        var fingerprint = Hashing.Submission(documents, externalReference: null);
        var replay = await FindSubmissionAsync(idempotencyKey, ct).ConfigureAwait(false);
        if (replay is not null)
        {
            return replay.Value.Owner == owner || owner is null
                ? Replay(replay.Value, fingerprint, applicationId, replay.Value.Owner)
                : new SubmitResult(SubmitOutcome.NotFound, applicationId);
        }

        try
        {
            await using var connection = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
            await using var tx = await connection.BeginTransactionAsync(ct).ConfigureAwait(false);
            var locked = await LockAsync(connection, tx, applicationId, ct).ConfigureAwait(false);
            if (!locked.Found || (owner is not null && locked.Owner != owner))
            {
                return new SubmitResult(SubmitOutcome.NotFound, applicationId);
            }

            // a supplement answers the process's request (S_dop) before the deadline; the process continues (V_OBRAVNAVI)
            // when the dispatcher passes it on as supplement-received. The same for the customer and the internal route.
            if (locked.Status != ApplicationStatus.AwaitingSupplement)
            {
                return new SubmitResult(SubmitOutcome.NotAwaitingSupplement, applicationId);
            }

            if (locked.Deadline <= clock.GetUtcNow())
            {
                return new SubmitResult(SubmitOutcome.SupplementDeadlinePassed, applicationId);
            }

            await using (var resume = new NpgsqlCommand("UPDATE applications SET status = @status WHERE id = @id", connection, tx))
            {
                resume.Parameters.AddWithValue("id", applicationId);
                resume.Parameters.AddWithValue("status", ApplicationStatus.InProgress);
                await resume.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            int round;
            await using (var next = new NpgsqlCommand("SELECT coalesce(max(round), 0) + 1 FROM submissions WHERE application_id = @id",
                             connection, tx))
            {
                next.Parameters.AddWithValue("id", applicationId);
                round = (int)(await next.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
            }

            var now = clock.GetUtcNow();
            var documentIds = await InsertSubmissionAsync(connection, tx, applicationId, round, idempotencyKey, fingerprint, documents, now, ct)
                .ConfigureAwait(false);
            await AppendEventAsync(connection, tx, applicationId, EventTypes.SupplementReceived, actor,
                new { round, documentIds }, now, ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
            return new SubmitResult(SubmitOutcome.Created, applicationId);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            var winner = await FindSubmissionAsync(idempotencyKey, ct).ConfigureAwait(false) ?? throw new InvalidOperationException(
                "unique violation without an existing submission", e);
            return Replay(winner, fingerprint, applicationId, owner ?? winner.Owner);
        }
    }

    /// <summary>Process step "Ustvari spis vloge". Idempotent: an open case file stays as it is. False if not found.</summary>
    public async Task<bool> OpenCaseFileAsync(Guid applicationId, string actor, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var tx = await connection.BeginTransactionAsync(ct).ConfigureAwait(false);
        string? status;
        await using (var select = new NpgsqlCommand("SELECT status FROM applications WHERE id = @id FOR UPDATE", connection, tx))
        {
            select.Parameters.AddWithValue("id", applicationId);
            status = (string?)await select.ExecuteScalarAsync(ct).ConfigureAwait(false);
        }

        if (status is null)
        {
            return false;
        }

        if (status == ApplicationStatus.Submitted)
        {
            var now = clock.GetUtcNow();
            int documentCount;
            await using (var update = new NpgsqlCommand("""
                UPDATE applications SET status = @status, case_file_created_at = @now WHERE id = @id;
                SELECT count(*)::int FROM documents WHERE application_id = @id
                """, connection, tx))
            {
                update.Parameters.AddWithValue("id", applicationId);
                update.Parameters.AddWithValue("status", ApplicationStatus.InProgress);
                update.Parameters.AddWithValue("now", now);
                documentCount = (int)(await update.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
            }

            await AppendEventAsync(connection, tx, applicationId, EventTypes.CaseFileCreated, actor, new { documentCount }, now, ct)
                .ConfigureAwait(false);
        }

        await tx.CommitAsync(ct).ConfigureAwait(false);
        return true;
    }

    public async Task<ApplicationResponse?> GetAsync(Guid applicationId, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("""
            SELECT a.external_reference, a.status, a.created_at, a.case_file_created_at,
                   (SELECT max(version) FROM records r WHERE r.application_id = a.id AND r.kind = 'extraction'),
                   (SELECT max(version) FROM records r WHERE r.application_id = a.id AND r.kind = 'vehicle_assessment'),
                   a.reference, a.owner, a.insurance_type, a.deductible, a.customer_number, a.application_date
            FROM applications a WHERE a.id = @id
            """, connection);
        command.Parameters.AddWithValue("id", applicationId);
        string? externalReference;
        string status;
        DateTimeOffset createdAt;
        DateTimeOffset? caseFileCreatedAt;
        int? extractionVersion, assessmentVersion, deductible;
        string reference;
        string? owner, insuranceType, customerNumber;
        DateOnly applicationDate;
        await using (var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                return null;
            }

            externalReference = reader.IsDBNull(0) ? null : reader.GetString(0);
            status = reader.GetString(1);
            createdAt = reader.GetFieldValue<DateTimeOffset>(2);
            caseFileCreatedAt = reader.IsDBNull(3) ? null : reader.GetFieldValue<DateTimeOffset>(3);
            extractionVersion = reader.IsDBNull(4) ? null : reader.GetInt32(4);
            assessmentVersion = reader.IsDBNull(5) ? null : reader.GetInt32(5);
            reference = reader.GetString(6);
            owner = reader.IsDBNull(7) ? null : reader.GetString(7);
            insuranceType = reader.IsDBNull(8) ? null : reader.GetString(8);
            deductible = reader.IsDBNull(9) ? null : reader.GetInt32(9);
            customerNumber = reader.IsDBNull(10) ? null : reader.GetString(10);
            applicationDate = reader.GetFieldValue<DateOnly>(11);
        }

        var documents = await ReadDocumentsAsync(connection, applicationId, kind: null, round: null, ct).ConfigureAwait(false);
        return new ApplicationResponse(applicationId, reference, externalReference, owner, customerNumber, insuranceType, deductible, status,
            createdAt, applicationDate, caseFileCreatedAt, documents, extractionVersion, assessmentVersion);
    }

    public async Task<IReadOnlyList<ApplicationSummary>> ListAsync(string? externalReference, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("""
            SELECT id, external_reference, status, created_at FROM applications
            WHERE @ref::text IS NULL OR external_reference = @ref
            ORDER BY created_at DESC LIMIT 200
            """, connection);
        command.Parameters.Add(new NpgsqlParameter("ref", NpgsqlDbType.Text) { Value = (object?)externalReference ?? DBNull.Value });
        var items = new List<ApplicationSummary>();
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            items.Add(new ApplicationSummary(reader.GetGuid(0), reader.IsDBNull(1) ? null : reader.GetString(1), reader.GetString(2),
                reader.GetFieldValue<DateTimeOffset>(3)));
        }

        return items;
    }

    /// <summary>Document metadata, optionally filtered; null if the application does not exist.</summary>
    public async Task<IReadOnlyList<DocumentResponse>?> GetDocumentsAsync(Guid applicationId, string? kind, int? round, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        if (!await ExistsAsync(connection, applicationId, ct).ConfigureAwait(false))
        {
            return null;
        }

        return await ReadDocumentsAsync(connection, applicationId, kind, round, ct).ConfigureAwait(false);
    }

    public async Task<DocumentContent?> GetDocumentContentAsync(Guid applicationId, Guid documentId, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("""
            SELECT content, media_type, file_name, sha256 FROM documents WHERE id = @doc AND application_id = @id
            """, connection);
        command.Parameters.AddWithValue("doc", documentId);
        command.Parameters.AddWithValue("id", applicationId);
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await reader.ReadAsync(ct).ConfigureAwait(false)
            ? new DocumentContent(reader.GetFieldValue<byte[]>(0), reader.GetString(1), reader.GetString(2), reader.GetString(3))
            : null;
    }

    /// <summary>Events of one application in order, after the given global sequence; null if not found.</summary>
    public async Task<IReadOnlyList<EventResponse>?> GetEventsAsync(Guid applicationId, long after, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        if (!await ExistsAsync(connection, applicationId, ct).ConfigureAwait(false))
        {
            return null;
        }

        await using var command = new NpgsqlCommand("""
            SELECT sequence, application_version, type, occurred_at, actor, payload::text FROM events
            WHERE application_id = @id AND sequence > @after ORDER BY sequence
            """, connection);
        command.Parameters.AddWithValue("id", applicationId);
        command.Parameters.AddWithValue("after", after);
        var items = new List<EventResponse>();
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            using var payload = JsonDocument.Parse(reader.GetString(5));
            items.Add(new EventResponse(reader.GetInt64(0), reader.GetInt32(1), reader.GetString(2),
                reader.GetFieldValue<DateTimeOffset>(3), reader.GetString(4), payload.RootElement.Clone()));
        }

        return items;
    }

    // --- helpers -----------------------------------------------------------------------------------------------

    /// <summary>The same key is a replay only with the same content, for the same application and the same owner.</summary>
    private static SubmitResult Replay((Guid ApplicationId, string Fingerprint, string? Owner) existing, string fingerprint,
        Guid? applicationId, string? owner) =>
        existing.Fingerprint == fingerprint && (applicationId is null || applicationId == existing.ApplicationId) && existing.Owner == owner
            ? new SubmitResult(SubmitOutcome.Replayed, existing.ApplicationId)
            : new SubmitResult(SubmitOutcome.Conflict, existing.ApplicationId);

    private async Task<(Guid ApplicationId, string Fingerprint, string? Owner)?> FindSubmissionAsync(string idempotencyKey, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT s.application_id, s.request_sha256, a.owner FROM submissions s JOIN applications a ON a.id = s.application_id
            WHERE s.idempotency_key = @key
            """);
        command.Parameters.AddWithValue("key", idempotencyKey);
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await reader.ReadAsync(ct).ConfigureAwait(false)
            ? (reader.GetGuid(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2))
            : null;
    }

    private static async Task<(bool Found, string? Owner, string? Status, DateTimeOffset? Deadline)> LockAsync(NpgsqlConnection connection,
        NpgsqlTransaction tx, Guid applicationId, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            SELECT owner, status, (supplement_request ->> 'deadline')::timestamptz FROM applications WHERE id = @id FOR UPDATE
            """, connection, tx);
        command.Parameters.AddWithValue("id", applicationId);
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await reader.ReadAsync(ct).ConfigureAwait(false)
            ? (true, reader.IsDBNull(0) ? null : reader.GetString(0), reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetFieldValue<DateTimeOffset>(2))
            : (false, null, null, null);
    }

    private static async Task<bool> ExistsAsync(NpgsqlConnection connection, Guid applicationId, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("SELECT 1 FROM applications WHERE id = @id", connection);
        command.Parameters.AddWithValue("id", applicationId);
        return await command.ExecuteScalarAsync(ct).ConfigureAwait(false) is not null;
    }

    private static async Task<List<Guid>> InsertSubmissionAsync(NpgsqlConnection connection, NpgsqlTransaction tx, Guid applicationId,
        int round, string idempotencyKey, string fingerprint, IReadOnlyList<UploadedDocument> documents, DateTimeOffset now,
        CancellationToken ct)
    {
        var submissionId = Guid.CreateVersion7();
        await using (var submission = new NpgsqlCommand("""
            INSERT INTO submissions (id, application_id, round, idempotency_key, request_sha256, received_at)
            VALUES (@id, @app, @round, @key, @sha, @now)
            """, connection, tx))
        {
            submission.Parameters.AddWithValue("id", submissionId);
            submission.Parameters.AddWithValue("app", applicationId);
            submission.Parameters.AddWithValue("round", round);
            submission.Parameters.AddWithValue("key", idempotencyKey);
            submission.Parameters.AddWithValue("sha", fingerprint);
            submission.Parameters.AddWithValue("now", now);
            await submission.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        var ids = new List<Guid>(documents.Count);
        foreach (var d in documents)
        {
            var id = Guid.CreateVersion7();
            await using var insert = new NpgsqlCommand("""
                INSERT INTO documents (id, application_id, submission_id, kind, view, file_name, media_type, size_bytes, sha256, content, created_at)
                VALUES (@id, @app, @sub, @kind, @view, @name, @type, @size, @sha, @content, @now)
                """, connection, tx);
            insert.Parameters.AddWithValue("id", id);
            insert.Parameters.AddWithValue("app", applicationId);
            insert.Parameters.AddWithValue("sub", submissionId);
            insert.Parameters.AddWithValue("kind", d.Kind.Kind);
            insert.Parameters.Add(new NpgsqlParameter("view", NpgsqlDbType.Text) { Value = (object?)d.Kind.View ?? DBNull.Value });
            insert.Parameters.AddWithValue("name", d.FileName);
            insert.Parameters.AddWithValue("type", d.MediaType);
            insert.Parameters.AddWithValue("size", d.Content.Length);
            insert.Parameters.AddWithValue("sha", d.Sha256);
            insert.Parameters.AddWithValue("content", d.Content);
            insert.Parameters.AddWithValue("now", now);
            await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            ids.Add(id);
        }

        return ids;
    }

    /// <summary>Appends an event with the next application version; the caller holds the row (or just created it).</summary>
    internal static async Task AppendEventAsync(NpgsqlConnection connection, NpgsqlTransaction tx, Guid applicationId, string type,
        string actor, object payload, DateTimeOffset now, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            WITH v AS (UPDATE applications SET version = version + 1 WHERE id = @app RETURNING version)
            INSERT INTO events (id, application_id, application_version, type, occurred_at, actor, payload)
            SELECT @id, @app, v.version, @type, @now, @actor, @payload FROM v
            """, connection, tx);
        command.Parameters.AddWithValue("id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("app", applicationId);
        command.Parameters.AddWithValue("type", type);
        command.Parameters.AddWithValue("now", now);
        command.Parameters.AddWithValue("actor", actor);
        command.Parameters.Add(new NpgsqlParameter("payload", NpgsqlDbType.Jsonb) { Value = JsonSerializer.Serialize(payload, Json) });
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<DocumentResponse>> ReadDocumentsAsync(NpgsqlConnection connection, Guid applicationId,
        string? kind, int? round, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            SELECT d.id, s.round, d.kind, d.view, d.file_name, d.media_type, d.size_bytes, d.sha256
            FROM documents d JOIN submissions s ON s.id = d.submission_id
            WHERE d.application_id = @id AND (@kind::text IS NULL OR d.kind = @kind) AND (@round::int IS NULL OR s.round = @round)
            ORDER BY s.round, d.id
            """, connection);
        command.Parameters.AddWithValue("id", applicationId);
        command.Parameters.Add(new NpgsqlParameter("kind", NpgsqlDbType.Text) { Value = (object?)kind ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter("round", NpgsqlDbType.Integer) { Value = (object?)round ?? DBNull.Value });
        var items = new List<DocumentResponse>();
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var id = reader.GetGuid(0);
            items.Add(new DocumentResponse(id, reader.GetInt32(1), reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.GetString(4), reader.GetString(5), reader.GetInt32(6), reader.GetString(7),
                $"/api/v1/applications/{applicationId}/documents/{id}/content"));
        }

        return items;
    }
}
