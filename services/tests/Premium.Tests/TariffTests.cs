using Premium.Api.Domain;

namespace Premium.Tests;

/// <summary>Tariff v1. The expected amounts in the theories (25 cases) are calculated by hand.</summary>
public class TariffTests
{
    private static readonly DateOnly Day = new(2026, 11, 16);
    private static readonly DateOnly AdultBirth = new(1980, 1, 1);
    private static readonly DateOnly OldLicense = new(2000, 1, 1);
    private static readonly DateOnly YoungBirth = new(2005, 1, 1); // 21 years old

    private static PremiumInput Mtpl(int kw, int premiumClass, bool young) =>
        new(Day, young ? YoungBirth : AdultBirth, OldLicense, kw, premiumClass, null);

    private static DateOnly RegisteredYearsAgo(int years) => new(Day.Year - years, Day.Month, Day.Day);

    [Theory]
    [InlineData(55, 8, false, "154.00")]    // 220 * 0.70
    [InlineData(56, 14, false, "270.00")]   // power band boundary: 56 kW is already the second band
    [InlineData(85, 14, false, "330.00")]   // new insurance: class 14 = 100 %
    [InlineData(51, 14, true, "286.00")]    // 220 * 1.30 (young driver)
    [InlineData(110, 5, false, "225.50")]   // 410 * 0.55
    [InlineData(130, 5, false, "225.50")]   // 130 kW is still the fourth band
    [InlineData(131, 5, false, "286.00")]   // 520 * 0.55
    [InlineData(208, 1, false, "234.00")]   // 520 * 0.45 (highest bonus)
    [InlineData(81, 18, false, "561.00")]   // 330 * 1.70 (malus)
    [InlineData(81, 20, true, "858.00")]    // 330 * 2.00 * 1.30
    [InlineData(75, 14, false, "270.00")]   // 75 kW is the upper bound of the second band
    [InlineData(76, 14, false, "330.00")]   // 76 kW is already the third band
    [InlineData(101, 14, false, "410.00")]  // 101 kW is already the fourth band
    [InlineData(130, 19, true, "986.05")]   // 410 * 1.85 * 1.30 = 986.05
    public void Mtpl_premium(int kw, int premiumClass, bool young, string expected)
    {
        var p = Tariff.Calculate(Mtpl(kw, premiumClass, young));

        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), p.Mtpl);
        Assert.Equal(0m, p.Casco);
        Assert.Equal(p.Mtpl, p.Total);
    }

    [Theory]
    [InlineData(18600, 3, 1, false, "632.40")]   // 18,600 * 3.4 %
    [InlineData(24000, 2, 2, false, "604.80")]   // 24,000 * 2.8 % * 0.90
    [InlineData(24000, 3, 2, false, "734.40")]   // the third year already has a higher rate
    [InlineData(13300, 4, 0, false, "520.03")]   // 13,300 * 3.4 % * 1.15 = 520.030
    [InlineData(8400, 10, 1, false, "352.80")]   // 10 years is still the 4.2 % rate
    [InlineData(5000, 11, 0, true, "388.70")]    // 5,000 * 5.2 % * 1.15 * 1.30
    [InlineData(18333, 3, 1, true, "810.32")]    // 810.3186 -> rounded once, at the end
    [InlineData(30000, 0, 2, false, "756.00")]   // brand new: 30,000 * 2.8 % * 0.90
    [InlineData(20000, 5, 0, true, "1016.60")]   // 20,000 * 3.4 % * 1.15 * 1.30
    public void Casco_premium(int value, int age, int deductible, bool young, string expected)
    {
        var input = Mtpl(85, 14, young) with { Casco = new CascoInput(value, deductible, RegisteredYearsAgo(age)) };

        var p = Tariff.Calculate(input);

        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), p.Casco);
        Assert.Equal(p.Mtpl + p.Casco, p.Total);
        Assert.Equal(age, p.Breakdown.Casco!.VehicleAge);
    }

    [Theory]
    [InlineData(60, 1, "157.95")]   // 270 * 0.45 * 1.30 = 157.95
    [InlineData(50, 7, "185.90")]   // 220 * 0.65 * 1.30 = 185.90
    public void Rounding_is_exact_decimal_without_binary_floating_point_errors(int kw, int premiumClass, string expected)
    {
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture),
            Tariff.Calculate(Mtpl(kw, premiumClass, young: true)).Mtpl);
    }

    [Fact]
    public void Class_scale_is_monotonic_and_bounded()
    {
        var factors = Enumerable.Range(1, 20).Select(Tariff.ClassFactor).ToList();

        Assert.Equal(factors.Order(), factors);
        Assert.Equal((0.45m, 1m, 2m), (factors[0], factors[13], factors[19]));
    }

    [Fact]
    public void Missing_premium_class_uses_the_starting_class()
    {
        var p = Tariff.Calculate(Mtpl(85, 14, false) with { PremiumClass = null });

        Assert.Equal(Tariff.StartingClass, p.Breakdown.PremiumClass);
        Assert.Equal(330.00m, p.Mtpl);
    }

    [Fact]
    public void Breakdown_explains_the_premium()
    {
        var input = Mtpl(110, 5, false) with { Casco = new CascoInput(18600, 1, new DateOnly(2023, 3, 14)) };

        var b = Tariff.Calculate(input).Breakdown;

        Assert.Equal((410m, 5, 0.55m, false, 1m), (b.MtplBase, b.PremiumClass, b.ClassFactor, b.YoungDriver, b.YoungDriverFactor));
        Assert.Equal(new CascoBreakdown(18600m, 3, 0.034m, 1, 1.00m), b.Casco);
    }

    [Theory]
    [InlineData(0, 14, 1)]   // power must be positive
    [InlineData(85, 0, 1)]   // class below 1
    [InlineData(85, 21, 1)]  // class above 20
    [InlineData(85, 14, 5)]  // deductible must be 0, 1 or 2
    public void Invalid_inputs_are_rejected(int kw, int premiumClass, int deductible)
    {
        var input = Mtpl(kw, premiumClass, false) with { Casco = new CascoInput(10000, deductible, RegisteredYearsAgo(3)) };

        Assert.Throws<ArgumentOutOfRangeException>(() => Tariff.Calculate(input));
    }

    [Fact]
    public void Full_years_and_young_driver_boundaries()
    {
        Assert.Equal(24, Tariff.FullYears(new DateOnly(2002, 11, 16), Day));
        Assert.Equal(23, Tariff.FullYears(new DateOnly(2002, 11, 17), Day));
        Assert.True(Tariff.IsYoungDriver(new DateOnly(2002, 11, 17), new DateOnly(2021, 1, 1), Day));    // 23 years old
        Assert.False(Tariff.IsYoungDriver(new DateOnly(2002, 11, 16), new DateOnly(2021, 1, 1), Day));   // turns 24 today
        Assert.True(Tariff.IsYoungDriver(AdultBirth, new DateOnly(2023, 11, 17), Day));                  // licence < 3 years
        Assert.False(Tariff.IsYoungDriver(AdultBirth, new DateOnly(2023, 11, 16), Day));
    }

    [Fact]
    public void Leap_day_birthday_is_completed_on_1_march_in_common_years()
    {
        // same convention as full_years in the Python calculator
        Assert.Equal(22, Tariff.FullYears(new DateOnly(2004, 2, 29), new DateOnly(2027, 2, 28)));
        Assert.Equal(23, Tariff.FullYears(new DateOnly(2004, 2, 29), new DateOnly(2027, 3, 1)));
        Assert.Equal(24, Tariff.FullYears(new DateOnly(2004, 2, 29), new DateOnly(2028, 2, 29)));
    }
}
