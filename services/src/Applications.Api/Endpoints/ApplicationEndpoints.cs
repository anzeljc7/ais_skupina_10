using Applications.Api.Contracts;
using Applications.Api.Data;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Net.Http.Headers;

namespace Applications.Api.Endpoints;

public static class ApplicationEndpoints
{
    public static IEndpointRouteBuilder MapApplicationEndpoints(this IEndpointRouteBuilder app)
    {
        var applications = app.MapGroup("/api/v1/applications").WithTags("Applications");

        applications.MapPost("/", Submit).WithName("SubmitApplication")
            .WithSummary("Customer submission: multipart/form-data, part names are document slots; requires an Idempotency-Key header.");
        applications.MapGet("/", List).WithName("ListApplications")
            .WithSummary("Applications, newest first, optionally by external reference (e.g. a test case id).");
        applications.MapGet("/{id:guid}", Get).WithName("GetApplication")
            .WithSummary("The application (spis vloge) with document metadata and the current record versions.");
        applications.MapPost("/{id:guid}/supplements", AddSupplement).WithName("AddSupplement")
            .WithSummary("Supplement from the customer (next round), same multipart format; requires an Idempotency-Key header.");
        applications.MapPost("/{id:guid}/case-file", OpenCaseFile).WithName("OpenCaseFile")
            .WithSummary("Process step \"Ustvari spis vloge\": opens the case file. Idempotent.");

        var documents = applications.MapGroup("/{id:guid}/documents").WithTags("Documents");
        documents.MapGet("/", ListDocuments).WithName("ListDocuments")
            .WithSummary("Document metadata, optionally by kind and round; never the content.");
        documents.MapGet("/{documentId:guid}/content", DocumentContent).WithName("GetDocumentContent")
            .WithSummary("The document as uploaded, with its media type; ETag is the SHA-256 of the content.");

        applications.MapGet("/{id:guid}/events", Events).WithTags("Events").WithName("ListEvents")
            .WithSummary("Event log of the application in order; `after` returns only events after that global sequence.");

        return app;
    }

    internal static async Task<Results<Created<ApplicationResponse>, Ok<ApplicationResponse>, ValidationProblem, ProblemHttpResult>> Submit(
        HttpRequest request, ApplicationStore store, CancellationToken ct)
    {
        var (submission, errors, tooLarge) = await SubmissionReader.ReadAsync(request, SubmissionReader.Kind.Internal, ct).ConfigureAwait(false);
        if (tooLarge)
        {
            return TooLarge();
        }

        if (submission is null)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var result = await store.SubmitAsync(submission.IdempotencyKey, submission.Test.ExternalReference, cover: null,
            new Applicant(Owner: null, submission.Test.CustomerNumber), submission.Test.ApplicationDate, submission.Documents,
            SubmissionReader.Actor(request), ct).ConfigureAwait(false);
        return await RespondAsync(result, store, ct).ConfigureAwait(false);
    }

    internal static async Task<Results<Created<ApplicationResponse>, Ok<ApplicationResponse>, ValidationProblem, ProblemHttpResult>> AddSupplement(
        Guid id, HttpRequest request, ApplicationStore store, CancellationToken ct)
    {
        var (submission, errors, tooLarge) = await SubmissionReader.ReadAsync(request, SubmissionReader.Kind.Supplement, ct).ConfigureAwait(false);
        if (tooLarge)
        {
            return TooLarge();
        }

        if (submission is null)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var result = await store.AddSupplementAsync(id, submission.IdempotencyKey, submission.Documents, SubmissionReader.Actor(request),
            owner: null, ct).ConfigureAwait(false);
        return await RespondAsync(result, store, ct).ConfigureAwait(false);
    }

    internal static async Task<Results<Ok<ApplicationListResponse>, ValidationProblem>> List(string? externalReference, ApplicationStore store,
        CancellationToken ct)
    {
        if (externalReference is { Length: > 100 })
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["externalReference"] = ["at most 100 characters"] });
        }

        return TypedResults.Ok(new ApplicationListResponse(await store.ListAsync(externalReference, ct).ConfigureAwait(false)));
    }

    internal static async Task<Results<Ok<ApplicationResponse>, ProblemHttpResult>> Get(Guid id, ApplicationStore store, CancellationToken ct) =>
        await store.GetAsync(id, ct).ConfigureAwait(false) is { } application ? TypedResults.Ok(application) : NotFound(id);

    internal static async Task<Results<Ok<ApplicationResponse>, ProblemHttpResult>> OpenCaseFile(Guid id, HttpRequest request,
        ApplicationStore store, CancellationToken ct)
    {
        if (!await store.OpenCaseFileAsync(id, SubmissionReader.Actor(request), ct).ConfigureAwait(false))
        {
            return NotFound(id);
        }

        return TypedResults.Ok((await store.GetAsync(id, ct).ConfigureAwait(false))!);
    }

    internal static async Task<Results<Ok<DocumentListResponse>, ProblemHttpResult>> ListDocuments(Guid id, string? kind, int? round,
        ApplicationStore store, CancellationToken ct) =>
        await store.GetDocumentsAsync(id, kind, round, ct).ConfigureAwait(false) is { } items
            ? TypedResults.Ok(new DocumentListResponse(items))
            : NotFound(id);

    internal static async Task<Results<FileContentHttpResult, ProblemHttpResult>> DocumentContent(Guid id, Guid documentId,
        ApplicationStore store, CancellationToken ct) =>
        await store.GetDocumentContentAsync(id, documentId, ct).ConfigureAwait(false) is { } document
            ? TypedResults.File(document.Content, document.MediaType, document.FileName,
                entityTag: new EntityTagHeaderValue($"\"{document.Sha256}\""))
            : TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Document not found",
                detail: $"No document '{documentId}' in application '{id}'.");

    internal static async Task<Results<Ok<EventListResponse>, ProblemHttpResult>> Events(Guid id, long? after, ApplicationStore store,
        CancellationToken ct) =>
        await store.GetEventsAsync(id, after ?? 0, ct).ConfigureAwait(false) is { } items
            ? TypedResults.Ok(new EventListResponse(items))
            : NotFound(id);

    private static async Task<Results<Created<ApplicationResponse>, Ok<ApplicationResponse>, ValidationProblem, ProblemHttpResult>> RespondAsync(
        SubmitResult result, ApplicationStore store, CancellationToken ct)
    {
        switch (result.Outcome)
        {
            case SubmitOutcome.NotFound:
                return NotFound(result.ApplicationId);
            case SubmitOutcome.Conflict:
                return TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "Idempotency key reused",
                    detail: "The Idempotency-Key was already used for a different submission.");
            case SubmitOutcome.NotAwaitingSupplement:
                return TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "No supplement requested",
                    detail: "The application does not wait for a supplement.");
            case SubmitOutcome.SupplementDeadlinePassed:
                return TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "Supplement deadline passed",
                    detail: "The deadline for the supplement has passed.");
        }

        var application = (await store.GetAsync(result.ApplicationId, ct).ConfigureAwait(false))!;
        return result.Outcome == SubmitOutcome.Created
            ? TypedResults.Created($"/api/v1/applications/{application.Id}", application)
            : TypedResults.Ok(application);
    }

    private static ProblemHttpResult NotFound(Guid id) =>
        TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Application not found", detail: $"No application '{id}'.");

    internal static ProblemHttpResult TooLarge() =>
        TypedResults.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: "Submission too large",
            detail: "At most 10 MB per file and 50 MB per submission.");
}
