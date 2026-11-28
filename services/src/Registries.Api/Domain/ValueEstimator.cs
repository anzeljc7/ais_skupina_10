namespace Registries.Api.Domain;

/// <summary>
/// Market value of a vehicle from the value catalog: new price x age factor x mileage factor x condition factor,
/// rounded to 100 EUR. Mirrors Registries.estimate_value in test-cases/calculator.
/// </summary>
public static class ValueEstimator
{
    public const int KmPerYear = 15_000;

    private static readonly decimal[] AgeFactors =
        [0.85m, 0.75m, 0.66m, 0.58m, 0.51m, 0.45m, 0.40m, 0.35m, 0.31m, 0.27m, 0.24m];

    /// <summary>Closed code list of conditions (values stay in Slovenian, as in the process model).</summary>
    public static readonly IReadOnlyDictionary<string, decimal> ConditionFactors = new Dictionary<string, decimal>
    {
        ["odlicno"] = 1.03m, ["dobro"] = 1.00m, ["slabse"] = 0.92m,
    };

    public static decimal AgeFactor(int years) =>
        years <= 10 ? AgeFactors[Math.Max(years, 0)] : Math.Max(0.10m, 0.24m - (0.02m * (years - 10)));

    public static decimal KmFactor(int km, int years)
    {
        var ratio = (decimal)km / (KmPerYear * Math.Max(years, 1));
        return ratio switch
        {
            <= 0.7m => 1.04m,
            <= 1.3m => 1.00m,
            <= 1.8m => 0.94m,
            _ => 0.88m,
        };
    }

    public static ValueEstimate Estimate(int newPrice, DateOnly firstRegistration, int km, string condition, DateOnly asOf)
    {
        if (!ConditionFactors.TryGetValue(condition, out var conditionFactor))
        {
            throw new ArgumentOutOfRangeException(nameof(condition), condition, "unknown condition");
        }

        ArgumentOutOfRangeException.ThrowIfNegative(km);
        var years = Dates.FullYears(firstRegistration, asOf);
        var ageFactor = AgeFactor(years);
        var kmFactor = KmFactor(km, years);
        var raw = newPrice * ageFactor * kmFactor * conditionFactor;
        var value = (int)(Math.Round(raw / 100m, 0, MidpointRounding.AwayFromZero) * 100m);
        return new ValueEstimate(value, newPrice, years, ageFactor, kmFactor, conditionFactor);
    }
}

public sealed record ValueEstimate(
    int Value,
    int NewPrice,
    int VehicleAge,
    decimal AgeFactor,
    decimal KmFactor,
    decimal ConditionFactor);
