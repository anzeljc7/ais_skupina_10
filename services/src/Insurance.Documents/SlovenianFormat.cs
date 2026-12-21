using System.Globalization;

namespace Insurance.Documents;

/// <summary>
/// Numbers and dates as a Slovenian customer reads them (1.044,90 EUR; 20. 1. 2027). The services run with invariant
/// globalization, so the format is spelled out instead of taken from the sl-SI culture.
/// </summary>
public static class SlovenianFormat
{
    /// <summary>1044.9 → "1.044,90 EUR".</summary>
    public static string Money(decimal amount) => Amount(amount) + " EUR";

    /// <summary>1044.9 → "1.044,90"; 18600 → "18.600,00".</summary>
    public static string Amount(decimal amount) => Swap(amount.ToString("#,0.00", CultureInfo.InvariantCulture));

    /// <summary>18600 → "18.600 EUR" (whole euros, e.g. a vehicle value).</summary>
    public static string WholeMoney(decimal amount) => Swap(decimal.Round(amount).ToString("#,0", CultureInfo.InvariantCulture)) + " EUR";

    /// <summary>1.3 → "1,3".</summary>
    public static string Factor(decimal factor) => factor.ToString("0.###", CultureInfo.InvariantCulture).Replace('.', ',');

    public static string Date(DateOnly date) => $"{date.Day}. {date.Month}. {date.Year}";

    /// <summary>1 leto, 2 leti, 3 leta, 5 let (Slovenian dual and plural).</summary>
    public static string Years(int n) => (n % 100) switch
    {
        1 => $"{n} leto",
        2 => $"{n} leti",
        3 or 4 => $"{n} leta",
        _ => $"{n} let",
    };

    private static string Swap(string invariant) =>
        string.Create(invariant.Length, invariant, (span, s) =>
        {
            for (var i = 0; i < s.Length; i++)
            {
                span[i] = s[i] switch { ',' => '.', '.' => ',', var c => c };
            }
        });
}
