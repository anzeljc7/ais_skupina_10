namespace Premium.Api.Domain;

/// <summary>
/// Tariff v1 of the fictional insurer. Mirrors test-cases/calculator/underwriting/tariff.py,
/// which is the oracle: for the same input both must give the same premium to the cent.
/// </summary>
public static class Tariff
{
    public const string Version = "tarifa-v1";
    public const int StartingClass = 14;
    public const int MinClass = 1;
    public const int MaxClass = 20;
    public const decimal YoungDriverFactor = 1.30m;
    public const int YoungDriverMaxAge = 24;
    public const int NewLicenseYears = 3;

    // base annual MTPL premium by engine power (upper bound in kW inclusive, EUR)
    private static readonly (int UpperKw, decimal Base)[] MtplBase =
        [(55, 220m), (75, 270m), (100, 330m), (130, 410m), (int.MaxValue, 520m)];

    // malus classes above the starting class, in percent
    private static readonly Dictionary<int, int> Malus = new()
    {
        [15] = 115, [16] = 130, [17] = 150, [18] = 170, [19] = 185, [20] = 200,
    };

    // annual casco rate by vehicle age (upper bound in years inclusive, share of the sum insured)
    private static readonly (int UpperYears, decimal Rate)[] CascoRates =
        [(2, 0.028m), (5, 0.034m), (10, 0.042m), (int.MaxValue, 0.052m)];

    /// <summary>Allowed deductibles (percent of the sum insured) and their factors.</summary>
    public static readonly IReadOnlyDictionary<int, decimal> DeductibleFactors = new Dictionary<int, decimal>
    {
        [0] = 1.15m, [1] = 1.00m, [2] = 0.90m,
    };

    public static int FullYears(DateOnly start, DateOnly end) =>
        end.Year - start.Year - ((end.Month, end.Day).CompareTo((start.Month, start.Day)) < 0 ? 1 : 0);

    public static bool IsYoungDriver(DateOnly birthDate, DateOnly licenseDate, DateOnly onDate) =>
        FullYears(birthDate, onDate) < YoungDriverMaxAge || FullYears(licenseDate, onDate) < NewLicenseYears;

    public static decimal ClassFactor(int premiumClass)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(premiumClass, MinClass);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(premiumClass, MaxClass);
        var percent = premiumClass <= StartingClass
            ? Math.Max(45, 100 - (5 * (StartingClass - premiumClass)))
            : Malus[premiumClass];
        return percent / 100m;
    }

    public static decimal MtplBaseFor(int powerKw)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(powerKw, 0);
        return MtplBase.First(b => powerKw <= b.UpperKw).Base;
    }

    public static decimal CascoRateFor(int vehicleAge)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(vehicleAge);
        return CascoRates.First(r => vehicleAge <= r.UpperYears).Rate;
    }

    /// <summary>Annual premium. Each part is rounded once, to the cent, half away from zero (= half up for positive amounts).</summary>
    public static PremiumCalculation Calculate(PremiumInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var premiumClass = input.PremiumClass ?? StartingClass;
        var young = IsYoungDriver(input.BirthDate, input.LicenseDate, input.CalculationDate);
        var youngFactor = young ? YoungDriverFactor : 1m;

        var mtplBase = MtplBaseFor(input.PowerKw);
        var classFactor = ClassFactor(premiumClass);
        var mtpl = RoundToCent(mtplBase * classFactor * youngFactor);

        CascoBreakdown? cascoBreakdown = null;
        var casco = 0m;
        if (input.Casco is { } c)
        {
            if (!DeductibleFactors.TryGetValue(c.Deductible, out var deductibleFactor))
            {
                throw new ArgumentOutOfRangeException(nameof(input), c.Deductible, "deductible must be 0, 1 or 2 %");
            }

            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(c.SumInsured, 0m);
            var age = FullYears(c.FirstRegistration, input.CalculationDate);
            var rate = CascoRateFor(age);
            casco = RoundToCent(c.SumInsured * rate * deductibleFactor * youngFactor);
            cascoBreakdown = new CascoBreakdown(c.SumInsured, age, rate, c.Deductible, deductibleFactor);
        }

        var breakdown = new PremiumBreakdown(mtplBase, premiumClass, classFactor, young, youngFactor, cascoBreakdown);
        return new PremiumCalculation(mtpl, casco, mtpl + casco, breakdown, Version);
    }

    private static decimal RoundToCent(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}

public sealed record PremiumInput(
    DateOnly CalculationDate,
    DateOnly BirthDate,
    DateOnly LicenseDate,
    int PowerKw,
    int? PremiumClass,
    CascoInput? Casco);

public sealed record CascoInput(decimal SumInsured, int Deductible, DateOnly FirstRegistration);

public sealed record PremiumCalculation(decimal Mtpl, decimal Casco, decimal Total, PremiumBreakdown Breakdown, string Tariff);

public sealed record PremiumBreakdown(
    decimal MtplBase,
    int PremiumClass,
    decimal ClassFactor,
    bool YoungDriver,
    decimal YoungDriverFactor,
    CascoBreakdown? Casco);

public sealed record CascoBreakdown(decimal SumInsured, int VehicleAge, decimal CascoRate, int Deductible, decimal DeductibleFactor);
