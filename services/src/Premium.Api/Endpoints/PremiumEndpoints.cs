using Microsoft.AspNetCore.Http.HttpResults;
using Premium.Api.Contracts;
using Premium.Api.Domain;

namespace Premium.Api.Endpoints;

public static class PremiumEndpoints
{
    public static IEndpointRouteBuilder MapPremiumEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/premiums").WithTags("Premiums");

        group.MapPost("/calculate", Calculate)
            .WithName("CalculatePremium")
            .WithSummary("Calculates the annual MTPL premium and, optionally, the casco premium by tariff v1.");

        return app;
    }

    internal static Results<Ok<PremiumResponse>, ValidationProblem> Calculate(PremiumRequest request)
    {
        var (errors, input) = PremiumRequestValidator.Validate(request);
        if (input is null)
        {
            return TypedResults.ValidationProblem(errors);
        }

        return TypedResults.Ok(PremiumResponse.From(Tariff.Calculate(input)));
    }
}
