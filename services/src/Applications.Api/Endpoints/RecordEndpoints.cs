using Applications.Api.Contracts;
using Applications.Api.Data;
using Applications.Api.Domain;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Applications.Api.Endpoints;

/// <summary>Records written by agents: extracted data (intake agent) and vehicle assessment (assessment agent).</summary>
public static class RecordEndpoints
{
    public static IEndpointRouteBuilder MapRecordEndpoints(this IEndpointRouteBuilder app)
    {
        var records = app.MapGroup("/api/v1/applications/{id:guid}").WithTags("Records");

        records.MapPut("/extraction", PutExtraction).WithName("PutExtraction")
            .WithSummary("Writes the extracted data; a new version unless the content equals the current version.");
        records.MapGet("/extraction", GetExtraction).WithName("GetExtraction")
            .WithSummary("The latest (or the given) version of the extracted data.");
        records.MapPut("/vehicle-assessment", PutAssessment).WithName("PutVehicleAssessment")
            .WithSummary("Writes the vehicle assessment; a new version unless the content equals the current version.");
        records.MapGet("/vehicle-assessment", GetAssessment).WithName("GetVehicleAssessment")
            .WithSummary("The latest (or the given) version of the vehicle assessment.");

        return app;
    }

    internal static async Task<Results<Ok<RecordWriteResponse>, ValidationProblem, ProblemHttpResult>> PutExtraction(Guid id,
        ExtractionRequest? request, HttpRequest http, RecordStore store, CancellationToken ct)
    {
        var errors = RecordValidation.Validate(request);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var result = await store.WriteAsync(id, RecordKinds.Extraction, request!, EventTypes.ExtractedDataRecorded,
            (data, version, sha) => new { version, sha256 = sha, missing = data.Missing }, SubmissionReader.Actor(http), ct)
            .ConfigureAwait(false);
        return result is null ? NotFound(id) : TypedResults.Ok(result);
    }

    internal static async Task<Results<Ok<RecordWriteResponse>, ValidationProblem, ProblemHttpResult>> PutAssessment(Guid id,
        VehicleAssessmentRequest? request, HttpRequest http, RecordStore store, CancellationToken ct)
    {
        var errors = RecordValidation.Validate(request);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var result = await store.WriteAsync(id, RecordKinds.VehicleAssessment, request!, EventTypes.VehicleAssessmentRecorded,
            (_, version, sha) => new { version, sha256 = sha }, SubmissionReader.Actor(http), ct).ConfigureAwait(false);
        return result is null ? NotFound(id) : TypedResults.Ok(result);
    }

    internal static Task<Results<Ok<RecordResponse>, ProblemHttpResult>> GetExtraction(Guid id, int? version, RecordStore store,
        CancellationToken ct) => ReadAsync(id, RecordKinds.Extraction, version, store, ct);

    internal static Task<Results<Ok<RecordResponse>, ProblemHttpResult>> GetAssessment(Guid id, int? version, RecordStore store,
        CancellationToken ct) => ReadAsync(id, RecordKinds.VehicleAssessment, version, store, ct);

    private static async Task<Results<Ok<RecordResponse>, ProblemHttpResult>> ReadAsync(Guid id, string kind, int? version,
        RecordStore store, CancellationToken ct)
    {
        var (found, record) = await store.ReadAsync(id, kind, version, ct).ConfigureAwait(false);
        if (!found)
        {
            return NotFound(id);
        }

        return record is null
            ? TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Record not found",
                detail: $"Application '{id}' has no {kind.Replace('_', ' ')}" + (version is null ? "." : $" version {version}."))
            : TypedResults.Ok(record);
    }

    private static ProblemHttpResult NotFound(Guid id) =>
        TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Application not found", detail: $"No application '{id}'.");
}
