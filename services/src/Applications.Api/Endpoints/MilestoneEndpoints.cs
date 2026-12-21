using System.Globalization;
using System.Text.RegularExpressions;
using Applications.Api.Contracts;
using Applications.Api.Data;
using Applications.Api.Domain;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Applications.Api.Endpoints;

/// <summary>
/// Milestones of the process the customer sees (internal routes, for the process and Offers). Each one checks the
/// transition (409 if not allowed), is a no-op when repeated (changed: false) and writes the event in the same transaction.
/// </summary>
public static partial class MilestoneEndpoints
{
    private const string DefaultRejection = "Vloge ne moremo obravnavati, ker podatki v njej niso veljavni.";

    public static IEndpointRouteBuilder MapMilestoneEndpoints(this IEndpointRouteBuilder app)
    {
        var milestones = app.MapGroup("/api/v1/applications/{id:guid}").WithTags("Milestones");

        milestones.MapPost("/supplement-request", RequestSupplement).WithName("RequestSupplement")
            .WithSummary("S_dop: ask the customer for a supplement (V_OBRAVNAVI → CAKA_DOPOLNITEV); missing are the intake agent's codes.");
        milestones.MapPost("/offer", SendOffer).WithName("SendOffer")
            .WithSummary("I_ponudba: the offer was sent (V_OBRAVNAVI → PONUDBA); the application keeps its snapshot.");
        milestones.MapPost("/offer-acceptance", AcceptOffer).WithName("AcceptOffer")
            .WithSummary("Offers: the customer accepted the offer (PONUDBA → SPREJETA).");
        milestones.MapPost("/policy", IssuePolicy).WithName("IssuePolicy")
            .WithSummary("E_sklenjeno: the policy is issued (SPREJETA or PONUDBA → SKLENJENO).");
        milestones.MapPost("/rejection", Reject).WithName("RejectApplication")
            .WithSummary("S_zavrni: the technician rejected the application (V_OBRAVNAVI → ZAVRNJENA).");
        milestones.MapPost("/closure", Close).WithName("CloseApplication")
            .WithSummary("E_zaprta: no supplement within 7 days (CAKA_DOPOLNITEV → ZAPRTA; also right after a supplement the process did not take).");
        milestones.MapPost("/offer-expiry", ExpireOffer).WithName("ExpireOffer")
            .WithSummary("E_potekla: the offer was not accepted within 30 days (PONUDBA → POTEKLA).");
        milestones.MapPost("/review-overdue", ReviewOverdue).WithName("ReviewOverdue")
            .WithSummary("E_vodja: the review takes more than 24 hours; only recorded in the event log.");

        return app;
    }

    internal static Task<Results<Ok<MilestoneResponse>, ValidationProblem, ProblemHttpResult>> RequestSupplement(Guid id,
        SupplementRequestInput? input, HttpRequest http, MilestoneStore store, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        if (input is null)
        {
            errors["body"] = ["a JSON body is required"];
        }
        else
        {
            if (input.Round is < 1 or > MissingDocuments.MaxRounds)
            {
                errors["round"] = [$"must be 1 to {MissingDocuments.MaxRounds}"];
            }

            if ((input.Missing is null || input.Missing.All(string.IsNullOrWhiteSpace)) && string.IsNullOrWhiteSpace(input.Comment))
            {
                errors["missing"] = ["missing documents or a comment are required"];
            }

            if (input.Comment?.Length > 2000)
            {
                errors["comment"] = ["at most 2000 characters"];
            }

            if (input.RequestedBy is not (null or "agent" or "tehnik"))
            {
                errors["requestedBy"] = ["agent or tehnik"];
            }
        }

        if (errors.Count > 0)
        {
            return Task.FromResult<Results<Ok<MilestoneResponse>, ValidationProblem, ProblemHttpResult>>(TypedResults.ValidationProblem(errors));
        }

        var missing = MissingDocuments.Map(input!.Missing ?? []);
        var request = new SupplementRequestView(input.Round, MissingDocuments.MaxRounds, store.Now + MissingDocuments.Deadline,
            MissingDocuments.Message(missing, input.Comment), missing);
        var requestedBy = input.RequestedBy ?? "agent";
        return ApplyAsync(id, new Milestone(EventTypes.SupplementRequested, Set(ApplicationStatus.InProgress), ApplicationStatus.AwaitingSupplement,
            // rounds only grow, so the same round is a retried connector, also after the customer answered
            s => s.SupplementRound == input.Round,
            new { request.Round, request.MaxRounds, request.Deadline, request.Message, request.Missing, requestedBy },
            SnapshotColumn.SupplementRequest, request, Reviewed: requestedBy == "tehnik",
            Check: s => s.SupplementRound > input.Round ? $"supplement round {s.SupplementRound} was already requested" : null),
            http, store, ct);
    }

    internal static Task<Results<Ok<MilestoneResponse>, ValidationProblem, ProblemHttpResult>> SendOffer(Guid id, OfferInput? input,
        HttpRequest http, MilestoneStore store, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        if (input is null)
        {
            errors["body"] = ["a JSON body is required"];
        }
        else
        {
            if (input.Number is null || !OfferNumber().IsMatch(input.Number))
            {
                errors["number"] = ["PON-yyyy-nnnn"];
            }

            var amounts = new[] { ("mtpl", input.Mtpl), ("casco", input.Casco), ("total", input.Total) };
            foreach (var (field, value) in amounts.Where(a => a.Item2 is null || !Amount().IsMatch(a.Item2)))
            {
                errors[field] = ["amount with two decimals, e.g. 412.50"];
            }

            if (!errors.Keys.Intersect(["mtpl", "casco", "total"]).Any()
                && Parse(input.Mtpl) + Parse(input.Casco) != Parse(input.Total))
            {
                errors["total"] = ["must be mtpl + casco"];
            }

            if (input.ValidUntil == default)
            {
                errors["validUntil"] = ["is required"];
            }

            foreach (var (field, value) in new[] { ("tariff", input.Tariff), ("rulesVersion", input.RulesVersion), ("justification", input.Justification) })
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    errors[field] = ["is required"];
                }
            }
        }

        if (errors.Count > 0)
        {
            return Task.FromResult<Results<Ok<MilestoneResponse>, ValidationProblem, ProblemHttpResult>>(TypedResults.ValidationProblem(errors));
        }

        var vehicle = input!.Vehicle is { } v && (v.Make is { Length: > 0 } || v.Registration is { Length: > 0 })
            ? new VehicleSummary(v.Make ?? "", v.Model ?? "", v.Registration ?? "")
            : null;
        var offer = new OfferSnapshot(input.Number!, input.Mtpl!, input.Casco!, input.Total!, input.ValidUntil, input.Tariff!, input.RulesVersion!,
            input.Considered?.Where(c => !string.IsNullOrWhiteSpace(c)).ToList() ?? [], input.Justification!, vehicle);
        return ApplyAsync(id, new Milestone(EventTypes.OfferSent, Set(ApplicationStatus.InProgress), ApplicationStatus.Offered,
            s => s.OfferNumber == offer.Number,
            new { offer, reviewed = input.Reviewed },
            SnapshotColumn.Offer, offer, Reviewed: input.Reviewed), http, store, ct);
    }

    internal static Task<Results<Ok<MilestoneResponse>, ValidationProblem, ProblemHttpResult>> AcceptOffer(Guid id,
        OfferAcceptanceInput? input, HttpRequest http, MilestoneStore store, CancellationToken ct)
    {
        if (input?.OfferNumber is null || !OfferNumber().IsMatch(input.OfferNumber))
        {
            return Task.FromResult<Results<Ok<MilestoneResponse>, ValidationProblem, ProblemHttpResult>>(
                TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["offerNumber"] = ["PON-yyyy-nnnn"] }));
        }

        var number = input.OfferNumber;
        return ApplyAsync(id, new Milestone(EventTypes.OfferAccepted, Set(ApplicationStatus.Offered), ApplicationStatus.Accepted,
            s => s.Status is ApplicationStatus.Accepted or ApplicationStatus.Insured && s.OfferNumber == number,
            new { offerNumber = number },
            Check: s => s.OfferNumber != number ? $"{number} is not the offer of this application" : null), http, store, ct);
    }

    internal static Task<Results<Ok<MilestoneResponse>, ValidationProblem, ProblemHttpResult>> IssuePolicy(Guid id, PolicyInput? input,
        HttpRequest http, MilestoneStore store, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        if (input is null)
        {
            errors["body"] = ["a JSON body is required"];
        }
        else
        {
            if (input.Number is null || !PolicyNumber().IsMatch(input.Number))
            {
                errors["number"] = ["POL-yyyy-nnnn"];
            }

            if (input.ValidFrom == default || input.ValidTo <= input.ValidFrom)
            {
                errors["validTo"] = ["validFrom is required and validTo must be after it"];
            }

            if (string.IsNullOrWhiteSpace(input.FileName))
            {
                errors["fileName"] = ["is required"];
            }
        }

        if (errors.Count > 0)
        {
            return Task.FromResult<Results<Ok<MilestoneResponse>, ValidationProblem, ProblemHttpResult>>(TypedResults.ValidationProblem(errors));
        }

        var policy = new PolicyView(input!.Number!, input.ValidFrom, input.ValidTo, input.FileName!);
        return ApplyAsync(id, new Milestone(EventTypes.PolicyIssued, Set(ApplicationStatus.Offered, ApplicationStatus.Accepted), ApplicationStatus.Insured,
            s => s.PolicyNumber == policy.Number,
            new { policy }, SnapshotColumn.Policy, policy), http, store, ct);
    }

    internal static Task<Results<Ok<MilestoneResponse>, ValidationProblem, ProblemHttpResult>> Reject(Guid id, RejectionInput? input,
        HttpRequest http, MilestoneStore store, CancellationToken ct)
    {
        if (input?.Reason?.Length > 2000)
        {
            return Task.FromResult<Results<Ok<MilestoneResponse>, ValidationProblem, ProblemHttpResult>>(
                TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["reason"] = ["at most 2000 characters"] }));
        }

        var rejection = new RejectionView(string.IsNullOrWhiteSpace(input?.Reason) ? DefaultRejection : input.Reason.Trim());
        return ApplyAsync(id, new Milestone(EventTypes.ApplicationRejected, Set(ApplicationStatus.InProgress), ApplicationStatus.Rejected,
            s => s.Status == ApplicationStatus.Rejected,
            new { rejection.Reason }, SnapshotColumn.Rejection, rejection, Reviewed: true), http, store, ct);
    }

    internal static Task<Results<Ok<MilestoneResponse>, ValidationProblem, ProblemHttpResult>> Close(Guid id, HttpRequest http,
        MilestoneStore store, CancellationToken ct) =>
        // the timer of the process decides: a supplement that came just before it but was not processed yet
        // (V_OBRAVNAVI, nothing after SupplementReceived) does not keep the application open
        ApplyAsync(id, new Milestone(EventTypes.ApplicationClosed, Set(ApplicationStatus.AwaitingSupplement, ApplicationStatus.InProgress),
            ApplicationStatus.Closed, s => s.Status == ApplicationStatus.Closed, new { },
            Check: s => s.Status == ApplicationStatus.InProgress && s.LastEvent != EventTypes.SupplementReceived
                ? $"the application does not wait for a supplement (status {s.Status})"
                : null), http, store, ct);

    internal static Task<Results<Ok<MilestoneResponse>, ValidationProblem, ProblemHttpResult>> ExpireOffer(Guid id, HttpRequest http,
        MilestoneStore store, CancellationToken ct) =>
        ApplyAsync(id, new Milestone(EventTypes.OfferExpired, Set(ApplicationStatus.Offered), ApplicationStatus.Expired, s => s.Status == ApplicationStatus.Expired,
            new { }), http, store, ct);

    internal static Task<Results<Ok<MilestoneResponse>, ValidationProblem, ProblemHttpResult>> ReviewOverdue(Guid id, HttpRequest http,
        MilestoneStore store, CancellationToken ct) =>
        ApplyAsync(id, new Milestone(EventTypes.ReviewOverdue, Set(ApplicationStatus.InProgress), null, s => s.LastEvent == EventTypes.ReviewOverdue,
            new { }), http, store, ct);

    private static async Task<Results<Ok<MilestoneResponse>, ValidationProblem, ProblemHttpResult>> ApplyAsync(Guid id, Milestone milestone,
        HttpRequest http, MilestoneStore store, CancellationToken ct)
    {
        var result = await store.ApplyAsync(id, milestone, SubmissionReader.Actor(http), ct).ConfigureAwait(false);
        return result.Outcome switch
        {
            MilestoneOutcome.NotFound => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Application not found",
                detail: $"No application with id '{id}'."),
            MilestoneOutcome.Conflict => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "Transition not allowed",
                detail: result.Detail),
            _ => TypedResults.Ok(new MilestoneResponse(id, result.Status!, result.Outcome == MilestoneOutcome.Changed)),
        };
    }

    private static HashSet<string> Set(params string[] statuses) => new(statuses, StringComparer.Ordinal);

    private static decimal Parse(string amount) => decimal.Parse(amount, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^PON-\d{4}-\d{4,}$")]
    private static partial Regex OfferNumber();

    [GeneratedRegex(@"^POL-\d{4}-\d{4,}$")]
    private static partial Regex PolicyNumber();

    [GeneratedRegex(@"^\d{1,7}\.\d{2}$")]
    private static partial Regex Amount();
}
