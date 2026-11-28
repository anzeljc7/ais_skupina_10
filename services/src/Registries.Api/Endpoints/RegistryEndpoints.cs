using Microsoft.AspNetCore.Http.HttpResults;
using Registries.Api.Contracts;
using Registries.Api.Data;
using Registries.Api.Domain;
using Registries.Api.Infrastructure;
using Registries.Api.Verification;

namespace Registries.Api.Endpoints;

public static class RegistryEndpoints
{
    public static IEndpointRouteBuilder MapRegistryEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1");

        var vehicles = api.MapGroup("/vehicles").WithTags("Vehicle register");
        vehicles.MapGet("/{registration}", GetVehicle).WithName("GetVehicle")
            .WithSummary("Vehicle by registration number (case and surrounding whitespace are ignored).");
        vehicles.MapGet("/", FindByVin).WithName("FindVehiclesByVin")
            .WithSummary("Vehicles with the given VIN (second lookup when the registration does not match).");

        api.MapGet("/customers/{customerId}/claims-history", GetClaimsHistory).WithTags("Claims history")
            .WithName("GetClaimsHistory")
            .WithSummary("Premium class and number of claims in the last 3 and 5 years on the given date.");

        api.MapPost("/value-estimates", EstimateValue).WithTags("Value catalog").WithName("EstimateValue")
            .WithSummary("Market value from the catalog, rounded to 100 EUR.");

        api.MapPost("/verifications", Verify).WithTags("Verification").WithName("VerifyApplication")
            .WithSummary("Compares the extracted application with the registries: facts for the DMN table and mismatches with evidence.");

        return app;
    }

    internal static Results<Ok<VehicleResponse>, ProblemHttpResult> GetVehicle(
        string registration, IRegistryRepository registry, FailureSimulator simulator)
    {
        if (simulator.IsUnavailable(registration))
        {
            return Unavailable();
        }

        var vehicle = registry.FindVehicle(registration);
        return vehicle is null
            ? NotFound("Vehicle not found", $"No vehicle with registration '{registration}'.")
            : TypedResults.Ok(VehicleResponse.From(vehicle));
    }

    internal static Results<Ok<List<VehicleResponse>>, ValidationProblem> FindByVin(string? vin, IRegistryRepository registry)
    {
        if (string.IsNullOrWhiteSpace(vin))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["vin"] = ["query parameter is required"] });
        }

        return TypedResults.Ok(registry.FindVehiclesByVin(vin).Select(VehicleResponse.From).ToList());
    }

    internal static Results<Ok<ClaimsHistory>, ValidationProblem> GetClaimsHistory(
        string customerId, DateOnly? asOf, IRegistryRepository registry)
    {
        if (asOf is null)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["asOf"] = ["query parameter is required (yyyy-MM-dd)"] });
        }

        return TypedResults.Ok(ClaimsHistory.From(registry.FindClaimsRecord(customerId), asOf.Value));
    }

    internal static Results<Ok<ValueEstimateResponse>, ValidationProblem, ProblemHttpResult> EstimateValue(
        ValueEstimateRequest request, IRegistryRepository registry)
    {
        var errors = RequestValidator.Validate(request);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var newPrice = registry.FindNewPrice(request.Make!, request.Model!);
        if (newPrice is null)
        {
            return NotFound("Model not in catalog", $"'{request.Make} {request.Model}' is not in the value catalog.");
        }

        var estimate = ValueEstimator.Estimate(newPrice.Value, request.FirstRegistration!.Value, request.Km!.Value,
            request.Condition!, request.AsOf!.Value);
        return TypedResults.Ok(new ValueEstimateResponse(estimate.Value, estimate));
    }

    internal static Results<Ok<VerificationResult>, ValidationProblem, ProblemHttpResult> Verify(
        VerificationRequest request, VerificationService verification, FailureSimulator simulator)
    {
        var (errors, input) = RequestValidator.Validate(request);
        if (input is null)
        {
            return TypedResults.ValidationProblem(errors);
        }

        return simulator.IsUnavailable(input.Registration) ? Unavailable() : TypedResults.Ok(verification.Verify(input));
    }

    private static ProblemHttpResult NotFound(string title, string detail) =>
        TypedResults.Problem(detail, statusCode: StatusCodes.Status404NotFound, title: title);

    private static ProblemHttpResult Unavailable() =>
        TypedResults.Problem("The vehicle register is temporarily unavailable (simulated failure).",
            statusCode: StatusCodes.Status503ServiceUnavailable, title: "Registry unavailable");
}
