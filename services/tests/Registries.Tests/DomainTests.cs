using Registries.Api.Domain;

namespace Registries.Tests;

public class ValueEstimatorTests
{
    private static readonly DateOnly Day = new(2026, 11, 16);

    [Theory]
    [InlineData(32000, "2023-03-14", 42300, "dobro", 18600)]     // 32,000 * 0.58 (3 years) * 1.00 * 1.00 = 18,560 -> 18,600
    [InlineData(22000, "2025-05-05", 14200, "odlicno", 17000)]   // 22,000 * 0.75 * 1.00 * 1.03 = 16,995 -> 17,000
    [InlineData(36000, "2020-05-20", 148000, "dobro", 13500)]    // 36,000 * 0.40 * 0.94 = 13,536 -> 13,500
    [InlineData(30000, "2013-04-04", 190500, "slabse", 5000)]    // 13 years: 30,000 * 0.18 * 1.00 * 0.92 = 4,968 -> 5,000
    public void Value_is_calculated_from_the_catalog_and_rounded_to_100(int newPrice, string firstRegistration, int km,
        string condition, int expected)
    {
        var estimate = ValueEstimator.Estimate(newPrice, DateOnly.Parse(firstRegistration, System.Globalization.CultureInfo.InvariantCulture),
            km, condition, Day);

        Assert.Equal(expected, estimate.Value);
    }

    [Fact]
    public void More_km_or_worse_condition_never_increases_the_value()
    {
        int V(int km, string condition) => ValueEstimator.Estimate(32000, new DateOnly(2021, 6, 6), km, condition, Day).Value;

        Assert.True(V(40000, "dobro") >= V(80000, "dobro") && V(80000, "dobro") >= V(120000, "dobro")
                    && V(120000, "dobro") >= V(160000, "dobro"));
        Assert.True(V(80000, "odlicno") >= V(80000, "dobro") && V(80000, "dobro") >= V(80000, "slabse"));
    }

    [Theory]
    [InlineData(10, "0.24")]
    [InlineData(11, "0.22")]
    [InlineData(17, "0.10")]   // floor
    [InlineData(30, "0.10")]
    public void Age_factor_after_ten_years_decreases_to_a_floor(int years, string expected)
    {
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), ValueEstimator.AgeFactor(years));
    }

    [Theory]
    [InlineData(31500, 3, "1.04")]    // ratio 0.70: still low mileage
    [InlineData(31501, 3, "1.00")]
    [InlineData(58500, 3, "1.00")]    // ratio 1.30
    [InlineData(81000, 3, "0.94")]    // ratio 1.80
    [InlineData(81001, 3, "0.88")]
    [InlineData(10000, 0, "1.04")]    // new vehicle counts as one year
    public void Km_factor_boundaries(int km, int years, string expected)
    {
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), ValueEstimator.KmFactor(km, years));
    }

    [Fact]
    public void Unknown_condition_is_rejected() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => ValueEstimator.Estimate(20000, Day, 1000, "kot nov", Day));
}

public class ClaimsHistoryTests
{
    private static readonly DateOnly Day = new(2026, 11, 16);

    [Fact]
    public void Three_and_five_year_windows_are_counted_in_full_years()
    {
        var record = new ClaimsRecord(12, [new DateOnly(2023, 11, 17), new DateOnly(2023, 11, 16), new DateOnly(2021, 11, 17)]);

        var history = ClaimsHistory.From(record, Day);

        // 2023-11-17 is 2 full years old (inside 3), 2023-11-16 exactly 3 (outside 3), 2021-11-17 is 4 (inside 5)
        Assert.Equal(new ClaimsHistory(true, 12, 1, 3), history);
    }

    [Fact]
    public void Missing_record_means_no_history() => Assert.Equal(ClaimsHistory.None, ClaimsHistory.From(null, Day));

    [Theory]
    [InlineData("S-1023", 18, 3, 3)]   // V23: three claims in three years
    [InlineData("S-1008", 12, 0, 1)]   // V08: one claim in 2023
    public void Claims_history_from_the_register(string customerId, int premiumClass, int claims3, int claims5)
    {
        var history = ClaimsHistory.From(TestRegistry.Instance.FindClaimsRecord(customerId), Day);

        Assert.Equal(new ClaimsHistory(true, premiumClass, claims3, claims5), history);
    }
}
