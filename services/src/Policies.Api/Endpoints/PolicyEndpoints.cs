using Insurance.Common.Auth;
using Microsoft.AspNetCore.Http.HttpResults;
using Policies.Api.Contracts;
using Policies.Api.Data;
using Policies.Api.Domain;
using Policies.Api.Integration;

namespace Policies.Api.Endpoints;

public static class PolicyEndpoints
{
    private const string AcceptedOfferStatus = "SPREJETA";

    public static IEndpointRouteBuilder MapPolicyEndpoints(this IEndpointRouteBuilder app)
    {
        var policies = app.MapGroup("/api/v1/policies").WithTags("Policies");
        policies.MapPost("/", Issue).WithName("IssuePolicy")
            .WithSummary("Step \"Izdaj polico\": issues the policy for the application's accepted offer; a repeated call returns it.");
        policies.MapGet("/{number}", Get).WithName("GetPolicy")
            .WithSummary("The policy (tests, diagnostics).");

        app.MapGet("/api/v1/me/applications/{id:guid}/policy/document", Document).WithTags("Customer").WithName("GetMyPolicyDocument")
            .WithSummary("The policy as PDF (polica-POL-....pdf).")
            .RequireAuthorization(CustomerAuth.Policy);

        return app;
    }

    internal static async Task<Results<Created<PolicyResponse>, Ok<PolicyResponse>, ValidationProblem, ProblemHttpResult>> Issue(
        IssuePolicyRequest? request, PolicyStore store, IOffersClient offers, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        if (request?.ApplicationId is null || request.ApplicationId == Guid.Empty)
        {
            errors["applicationId"] = ["is required"];
        }

        if (string.IsNullOrWhiteSpace(request?.OfferNumber))
        {
            errors["offerNumber"] = ["is required"];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var applicationId = request!.ApplicationId!.Value;
        // a retried step returns the policy without asking Offers again
        if (await store.FindByApplicationAsync(applicationId, ct).ConfigureAwait(false) is { } issued)
        {
            return issued.OfferNumber == request.OfferNumber
                ? TypedResults.Ok(issued)
                : Conflict($"The application already has policy {issued.Number} for offer {issued.OfferNumber}.");
        }

        AcceptedOffer? offer;
        try
        {
            offer = await offers.GetAsync(request.OfferNumber!, ct).ConfigureAwait(false);
        }
        catch (OffersUnavailableException)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Offers unavailable",
                detail: "The offer could not be read; try again.");
        }

        if (offer is null)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "Unknown offer",
                detail: $"Offers does not know '{request.OfferNumber}'.");
        }

        if (offer.ApplicationId != applicationId)
        {
            return Conflict($"{offer.Number} is not the offer of application {applicationId}.");
        }

        if (offer.Status != AcceptedOfferStatus)
        {
            return Conflict($"{offer.Number} is not accepted (status {offer.Status}).");
        }

        var (policy, created) = await store.IssueAsync(offer, ct).ConfigureAwait(false);
        return created ? TypedResults.Created($"/api/v1/policies/{policy.Number}", policy) : TypedResults.Ok(policy);
    }

    internal static async Task<Results<Ok<PolicyResponse>, ProblemHttpResult>> Get(string number, PolicyStore store, CancellationToken ct) =>
        await store.GetAsync(number, ct).ConfigureAwait(false) is { } policy
            ? TypedResults.Ok(policy)
            : TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Policy not found", detail: $"No policy '{number}'.");

    internal static async Task<Results<FileContentHttpResult, ProblemHttpResult>> Document(Guid id, HttpContext http, PolicyStore store,
        CancellationToken ct) =>
        await store.GetForCustomerAsync(http.User.CustomerId(), id, ct).ConfigureAwait(false) is { } policy
            ? TypedResults.File(PolicyDocument.Render(policy), "application/pdf", policy.FileName)
            : TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Policy not found",
                detail: $"Your application '{id}' has no policy.");

    private static ProblemHttpResult Conflict(string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "Policy cannot be issued", detail: detail);
}
