using Applications.Api.Contracts;
using Applications.Api.Data;
using Insurance.Common.Auth;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Net.Http.Headers;

namespace Applications.Api.Endpoints;

/// <summary>
/// The customer's routes (portal): only with the customer's token, and only the customer's own applications; another
/// customer's application is 404, so nobody learns whether it exists.
/// </summary>
public static class CustomerEndpoints
{
    private const string Url = "/api/v1/me/applications";
    private const string Actor = "stranka";

    public static IEndpointRouteBuilder MapCustomerEndpoints(this IEndpointRouteBuilder app)
    {
        var me = app.MapGroup(Url).WithTags("Customer").RequireAuthorization(CustomerAuth.Policy);

        me.MapGet("/", List).WithName("ListMyApplications")
            .WithSummary("The customer's applications, newest first, as the customer sees them.");
        me.MapGet("/{id:guid}", Get).WithName("GetMyApplication")
            .WithSummary("One of the customer's applications.");
        me.MapPost("/", Submit).WithName("SubmitMyApplication")
            .WithSummary("New application: multipart/form-data with insuranceType (AO, AO+KASKO), deductible (0, 1, 2; casco only), " +
                         "the customer's text (part vloga) and one part per document slot; prometno_dovoljenje is required; " +
                         "requires an Idempotency-Key header.");
        me.MapPost("/{id:guid}/supplements", AddSupplement).WithName("SupplementMyApplication")
            .WithSummary("Supplement while the application waits for one (CAKA_DOPOLNITEV, otherwise 409): files for the requested " +
                         "slots and/or a message (part sporocilo); requires an Idempotency-Key header.");
        me.MapGet("/{id:guid}/documents/{documentId:guid}/content", DocumentContent).WithName("GetMyDocumentContent")
            .WithSummary("A document of the customer's application, as uploaded.");

        return app;
    }

    internal static async Task<Ok<CustomerApplicationList>> List(HttpContext http, CustomerStore store, CancellationToken ct) =>
        TypedResults.Ok(new CustomerApplicationList(await store.ListAsync(http.User.CustomerId(), ct).ConfigureAwait(false)));

    internal static async Task<Results<Ok<CustomerApplication>, ProblemHttpResult>> Get(Guid id, HttpContext http, CustomerStore store,
        CancellationToken ct) =>
        await store.GetAsync(http.User.CustomerId(), id, ct).ConfigureAwait(false) is { } application
            ? TypedResults.Ok(application)
            : NotFound(id);

    internal static async Task<Results<Created<CustomerApplication>, Ok<CustomerApplication>, ValidationProblem, ProblemHttpResult>> Submit(
        HttpContext http, ApplicationStore applications, CustomerStore customers, CancellationToken ct)
    {
        var (submission, errors, tooLarge) = await SubmissionReader.ReadAsync(http.Request, SubmissionReader.Kind.Customer, ct)
            .ConfigureAwait(false);
        if (tooLarge)
        {
            return ApplicationEndpoints.TooLarge();
        }

        if (submission is null)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var owner = http.User.CustomerId();
        var result = await applications.SubmitAsync(submission.IdempotencyKey, externalReference: null, submission.Cover,
            new Applicant(owner, http.User.CustomerNumber()), applicationDate: null, submission.Documents, Actor, ct).ConfigureAwait(false);
        return await RespondAsync(result, owner, customers, ct).ConfigureAwait(false);
    }

    internal static async Task<Results<Created<CustomerApplication>, Ok<CustomerApplication>, ValidationProblem, ProblemHttpResult>> AddSupplement(
        Guid id, HttpContext http, ApplicationStore applications, CustomerStore customers, CancellationToken ct)
    {
        var (submission, errors, tooLarge) = await SubmissionReader.ReadAsync(http.Request, SubmissionReader.Kind.Supplement, ct)
            .ConfigureAwait(false);
        if (tooLarge)
        {
            return ApplicationEndpoints.TooLarge();
        }

        if (submission is null)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var owner = http.User.CustomerId();
        var result = await applications.AddSupplementAsync(id, submission.IdempotencyKey, submission.Documents, Actor, owner, ct)
            .ConfigureAwait(false);
        return await RespondAsync(result, owner, customers, ct).ConfigureAwait(false);
    }

    internal static async Task<Results<FileContentHttpResult, ProblemHttpResult>> DocumentContent(Guid id, Guid documentId, HttpContext http,
        CustomerStore store, CancellationToken ct) =>
        await store.GetDocumentContentAsync(http.User.CustomerId(), id, documentId, ct).ConfigureAwait(false) is { } document
            ? TypedResults.File(document.Content, document.MediaType, document.FileName,
                entityTag: new EntityTagHeaderValue($"\"{document.Sha256}\""))
            : TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Document not found",
                detail: $"No document '{documentId}' in your application '{id}'.");

    private static async Task<Results<Created<CustomerApplication>, Ok<CustomerApplication>, ValidationProblem, ProblemHttpResult>> RespondAsync(
        SubmitResult result, string owner, CustomerStore customers, CancellationToken ct)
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

        var application = (await customers.GetAsync(owner, result.ApplicationId, ct).ConfigureAwait(false))!;
        return result.Outcome == SubmitOutcome.Created
            ? TypedResults.Created($"{Url}/{application.Id}", application)
            : TypedResults.Ok(application);
    }

    private static ProblemHttpResult NotFound(Guid id) =>
        TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Application not found",
            detail: $"You have no application '{id}'.");
}
