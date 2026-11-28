namespace Registries.Api.Domain;

/// <summary>A vehicle as recorded in the (simulated) national vehicle register.</summary>
public sealed record Vehicle(
    string Registration,
    string Vin,
    string Make,
    string Model,
    DateOnly FirstRegistration,
    int PowerKw,
    string Owner,
    string? User);

/// <summary>A customer's record in the (simulated) claims history register.</summary>
public sealed record ClaimsRecord(int PremiumClass, IReadOnlyList<DateOnly> Claims);

/// <summary>Premium class and number of claims in the last 3 and 5 years on a given date.</summary>
public sealed record ClaimsHistory(bool Exists, int? PremiumClass, int Claims3Years, int Claims5Years)
{
    public static readonly ClaimsHistory None = new(false, null, 0, 0);

    public static ClaimsHistory From(ClaimsRecord? record, DateOnly asOf)
    {
        if (record is null)
        {
            return None;
        }

        var ages = record.Claims.Select(d => Dates.FullYears(d, asOf)).ToList();
        return new ClaimsHistory(true, record.PremiumClass, ages.Count(a => a < 3), ages.Count(a => a < 5));
    }
}

public static class Dates
{
    /// <summary>Number of completed years between two dates.</summary>
    public static int FullYears(DateOnly start, DateOnly end) =>
        end.Year - start.Year - ((end.Month, end.Day).CompareTo((start.Month, start.Day)) < 0 ? 1 : 0);
}
