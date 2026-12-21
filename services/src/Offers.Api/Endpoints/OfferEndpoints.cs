using System.Globalization;
using System.Text.RegularExpressions;
using Insurance.Common.Auth;
using Insurance.Common.Process;
using Microsoft.AspNetCore.Http.HttpResults;
using Offers.Api.Contracts;
using Offers.Api.Data;
using Offers.Api.Domain;
using Offers.Api.Integration;

namespace Offers.Api.Endpoints;

public static partial class OfferEndpoints
{
    /// <summary>Message of the process (I_sprejem), correlated by the application id.</summary>
    public const string OfferAcceptedMessage = "offer-accepted";

    public static IEndpointRouteBuilder MapOfferEndpoints(this IEndpointRouteBuilder app)
    {
        var offers = app.MapGroup("/api/v1/offers").WithTags("Offers");
        offers.MapPost("/", Create).WithName("CreateOffer")
            .WithSummary("Step \"Sestavi in preveri ponudbo\": composes and checks the application's offer; a repeated call returns it.");
        offers.MapGet("/{number}", Get).WithName("GetOffer")
            .WithSummary("The offer with its owner and status (for Policies).");
        offers.MapPost("/{number}/acceptance", AcceptInternal).WithName("AcceptOffer")
            .WithSummary("Acceptance without a customer token, for applications submitted without an owner (process test); " +
                         "the same as the customer's acceptance otherwise.");

        var me = app.MapGroup("/api/v1/me/applications/{id:guid}/offer").WithTags("Customer").RequireAuthorization(CustomerAuth.Policy);
        me.MapPost("/acceptance", Accept).WithName("AcceptMyOffer")
            .WithSummary("The customer accepts the offer: { offerNumber, termsAccepted: true } → 204; the process continues to the policy.");
        me.MapGet("/document", Document).WithName("GetMyOfferDocument")
            .WithSummary("The offer as PDF (ponudba-PON-....pdf).");

        return app;
    }

    internal static async Task<Results<Created<OfferResponse>, Ok<OfferResponse>, ValidationProblem, ProblemHttpResult>> Create(
        CreateOfferRequest? request, OfferStore store, CancellationToken ct)
    {
        var errors = Validate(request, out var premium);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        if (premium!.Mtpl + premium.Casco != premium.Total)
        {
            // the premium record itself is inconsistent: no offer, the process gets an incident
            return TypedResults.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "Premium does not add up",
                detail: $"mtpl {request!.Premium!.Mtpl} + casco {request.Premium.Casco} is not total {request.Premium.Total}.");
        }

        var (justification, source) = OfferComposer.Justification(request!.Justification, premium);
        var casco = premium.Breakdown.Casco;
        var (offer, created) = await store.CreateAsync(new NewOffer(
            request.ApplicationId!.Value, string.IsNullOrWhiteSpace(request.Owner) ? null : request.Owner,
            casco is null ? "AO" : "AO+KASKO", casco?.Deductible,
            premium.Mtpl, premium.Casco, premium.Total, premium.Tariff, request.RulesVersion!,
            OfferComposer.Considered(premium, request.Vehicle), justification, source,
            source == OfferComposer.FromTemplate ? request.Justification : null,
            request.Premium!, request.Customer, request.Vehicle, request.Reviewed), ct).ConfigureAwait(false);
        return created ? TypedResults.Created($"/api/v1/offers/{offer.Number}", offer) : TypedResults.Ok(offer);
    }

    internal static async Task<Results<Ok<OfferResponse>, ProblemHttpResult>> Get(string number, OfferStore store, CancellationToken ct) =>
        await store.GetAsync(number, ct).ConfigureAwait(false) is { } offer
            ? TypedResults.Ok(offer)
            : TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Offer not found", detail: $"No offer '{number}'.");

    internal static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> Accept(Guid id, AcceptanceRequest? request,
        HttpContext http, OfferStore store, IProcessMessages process, IApplicationsMilestones applications, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request?.OfferNumber))
        {
            errors["offerNumber"] = ["is required"];
        }

        if (request?.TermsAccepted != true)
        {
            errors["termsAccepted"] = ["the terms must be accepted"];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        return await AcceptAsync(http.User.CustomerId(), id, request!.OfferNumber!, store, process, applications, ct).ConfigureAwait(false);
    }

    internal static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> AcceptInternal(string number, OfferStore store,
        IProcessMessages process, IApplicationsMilestones applications, CancellationToken ct)
    {
        if (await store.GetAsync(number, ct).ConfigureAwait(false) is not { } offer)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Offer not found", detail: $"No offer '{number}'.");
        }

        return await AcceptAsync(owner: null, offer.ApplicationId, number, store, process, applications, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Accepts the offer: the process gets offer-accepted first (the offer row stays locked), then the acceptance is
    /// committed and Applications told (best effort). Owner null skips the owner check (internal route).
    /// </summary>
    private static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> AcceptAsync(string? owner, Guid applicationId,
        string offerNumber, OfferStore store, IProcessMessages process, IApplicationsMilestones applications, CancellationToken ct)
    {
        try
        {
            var (outcome, offer) = await store.AcceptAsync(owner, applicationId, offerNumber,
                (offer, token) => process.PublishAsync(new ProcessMessage(OfferAcceptedMessage, offer.ApplicationId.ToString(),
                    $"{OfferAcceptedMessage}:{offer.Number}", TimeSpan.FromDays(1)), token), ct).ConfigureAwait(false);
            switch (outcome)
            {
                case AcceptOutcome.Accepted or AcceptOutcome.AlreadyAccepted:
                    await applications.OfferAcceptedAsync(applicationId, offer!.Number, ct).ConfigureAwait(false);
                    return TypedResults.NoContent();
                case AcceptOutcome.NotFound:
                    return NotFound(applicationId);
                case AcceptOutcome.WrongNumber:
                    return Conflict($"'{offerNumber}' is not the offer of this application.");
                case AcceptOutcome.Expired:
                    return Conflict($"The offer expired on {offer!.ValidUntil.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.");
                default:
                    return Conflict("The offer is not open.");
            }
        }
        catch (ProcessUnavailableException)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Try again later",
                detail: "The acceptance could not be passed on; nothing changed.");
        }
    }

    internal static async Task<Results<FileContentHttpResult, ProblemHttpResult>> Document(Guid id, HttpContext http, OfferStore store,
        CancellationToken ct)
    {
        if (await store.GetForCustomerAsync(http.User.CustomerId(), id, ct).ConfigureAwait(false) is not { } offer)
        {
            return NotFound(id);
        }

        return TypedResults.File(OfferDocument.Render(offer), "application/pdf", OfferDocument.FileName(offer.Number));
    }

    private static Dictionary<string, string[]> Validate(CreateOfferRequest? request, out OfferComposer.Premium? premium)
    {
        premium = null;
        var errors = new Dictionary<string, string[]>();
        if (request is null)
        {
            errors["body"] = ["a JSON body is required"];
            return errors;
        }

        if (request.ApplicationId is null || request.ApplicationId == Guid.Empty)
        {
            errors["applicationId"] = ["is required"];
        }

        if (string.IsNullOrWhiteSpace(request.RulesVersion))
        {
            errors["rulesVersion"] = ["is required"];
        }

        var p = request.Premium;
        if (p is null)
        {
            errors["premium"] = ["the premium record is required"];
            return errors;
        }

        var amounts = new Dictionary<string, decimal>();
        foreach (var (field, value) in new[] { ("mtpl", p.Mtpl), ("casco", p.Casco), ("total", p.Total) })
        {
            if (value is null || !Amount().IsMatch(value))
            {
                errors[$"premium.{field}"] = ["amount with two decimals, e.g. 412.50"];
            }
            else
            {
                amounts[field] = decimal.Parse(value, CultureInfo.InvariantCulture);
            }
        }

        if (p.Breakdown is null)
        {
            errors["premium.breakdown"] = ["is required"];
        }

        if (string.IsNullOrWhiteSpace(p.Tariff))
        {
            errors["premium.tariff"] = ["is required"];
        }

        if (p.Breakdown?.Casco is null && amounts.GetValueOrDefault("casco") != 0)
        {
            errors["premium.casco"] = ["casco amount without a casco breakdown"];
        }

        if (errors.Count == 0)
        {
            premium = new OfferComposer.Premium(amounts["mtpl"], amounts["casco"], amounts["total"], p.Breakdown!, p.Tariff!);
        }

        return errors;
    }

    private static ProblemHttpResult NotFound(Guid id) =>
        TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Offer not found", detail: $"Your application '{id}' has no offer.");

    private static ProblemHttpResult Conflict(string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "Offer cannot be accepted", detail: detail);

    [GeneratedRegex(@"^\d{1,9}\.\d{2}$")]
    private static partial Regex Amount();
}
