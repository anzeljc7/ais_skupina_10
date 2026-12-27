using System.Globalization;
using System.Text.RegularExpressions;
using Insurance.Common;
using Offers.Api.Contracts;

namespace Offers.Api.Domain;

/// <summary>
/// Composes and checks the offer (konkretizacija 4.3, step "Sestavi in preveri ponudbo"): the parts must add up to the
/// total, what was considered comes from the premium breakdown, and every amount in the agent's justification must be
/// one of the premium record's values; otherwise the offer gets a neutral template text.
/// </summary>
public static partial class OfferComposer
{
    public const int ValidityDays = 30;
    public const int StartingPremiumClass = 14;
    public const string FromAgent = "agent";
    public const string FromTemplate = "predloga";
    public const int MaxJustificationLength = 4000;

    public sealed record Premium(decimal Mtpl, decimal Casco, decimal Total, PremiumBreakdown Breakdown, string Tariff)
    {
        public bool IsCasco => Breakdown.Casco is not null;
    }

    /// <summary>What the customer can see was taken into account, in the customer's language.</summary>
    public static IReadOnlyList<string> Considered(Premium premium, VehicleInfo? vehicle)
    {
        var b = premium.Breakdown;
        var considered = new List<string>
        {
            b.PremiumClass == StartingPremiumClass
                ? $"začetni premijski razred {StartingPremiumClass}"
                : $"premijski razred {b.PremiumClass} iz evidence škodnega dogajanja",
        };
        if (vehicle?.PowerKw is { } kw)
        {
            considered.Add($"moč motorja {kw} kW");
        }

        if (b.YoungDriver)
        {
            considered.Add("mladi voznik (mlajši od 24 let ali izpit manj kot 3 leta)");
        }

        if (b.Casco is { } casco)
        {
            considered.Add($"vozilo staro {SlovenianFormat.Years(casco.VehicleAge)}");
            considered.Add($"vrednost vozila {SlovenianFormat.WholeMoney(casco.SumInsured)} (zavarovalna vsota za kasko)");
            considered.Add($"franšiza {casco.Deductible} %");
        }

        return considered;
    }

    /// <summary>The neutral text when the agent's justification does not pass the check.</summary>
    public static string Template(Premium premium)
    {
        var b = premium.Breakdown;
        var text = $"Premija za obvezno avtomobilsko zavarovanje (AO) znaša {SlovenianFormat.Money(premium.Mtpl)} in upošteva " +
                   (b.PremiumClass == StartingPremiumClass ? "začetni premijski razred" : $"premijski razred {b.PremiumClass}") +
                   (b.YoungDriver ? " ter doplačilo za mladega voznika." : ".");
        if (b.Casco is { } casco)
        {
            text += $" Kasko znaša {SlovenianFormat.Money(premium.Casco)} za vrednost vozila {SlovenianFormat.WholeMoney(casco.SumInsured)} " +
                    $"s franšizo {casco.Deductible} %.";
        }

        return text + $" Skupna letna premija je {SlovenianFormat.Money(premium.Total)} po tarifi {premium.Tariff}.";
    }

    /// <summary>The agent's text if every amount in it is a value of the premium record, else the template.</summary>
    public static (string Text, string Source) Justification(string? agentText, Premium premium)
    {
        if (string.IsNullOrWhiteSpace(agentText) || agentText.Length > MaxJustificationLength)
        {
            return (Template(premium), FromTemplate);
        }

        var allowed = RecordValues(premium);
        return Amounts(agentText).All(allowed.Contains) ? (agentText.Trim(), FromAgent) : (Template(premium), FromTemplate);
    }

    /// <summary>Every number of the premium record: amounts, factors, the sum insured and the rate.</summary>
    public static IReadOnlySet<decimal> RecordValues(Premium premium)
    {
        var b = premium.Breakdown;
        var values = new HashSet<decimal> { premium.Mtpl, premium.Casco, premium.Total, b.MtplBase, b.ClassFactor, b.YoungDriverFactor };
        if (b.Casco is { } casco)
        {
            values.UnionWith([casco.SumInsured, casco.CascoRate, casco.DeductibleFactor]);
        }

        return values;
    }

    /// <summary>
    /// Amounts in a text: numbers with a currency before or after them, in any case (18.600 EUR, 412,5 €, 950 evrov,
    /// € 857,90) and numbers with two decimals (1.044,90; 412.50). Whole numbers without a currency (premium class 5,
    /// 110 kW, 3 leta, 1 %) are not amounts.
    /// </summary>
    public static IEnumerable<decimal> Amounts(string text)
    {
        foreach (Match match in AmountPattern().Matches(text))
        {
            var whole = decimal.Parse(match.Groups["a"].Value.Replace(".", "", StringComparison.Ordinal), CultureInfo.InvariantCulture);
            var fraction = match.Groups["b"].Success ? decimal.Parse("0." + match.Groups["b"].Value, CultureInfo.InvariantCulture) : 0m;
            yield return whole + fraction;
        }
    }

    // a: whole part (thousands with dots); b: one or two decimals after a comma, or two after a dot
    [GeneratedRegex(@"(?<![\d.,])(?:(?<a>\d{1,3}(?:\.\d{3})+|\d+)(?:,(?<b>\d{1,2}))?\s?(?:eur|€|evr)" +
                    @"|(?:\beur\w*|€)\s?(?<a>\d{1,3}(?:\.\d{3})+|\d+)(?:,(?<b>\d{1,2}))?(?![\d,])" +
                    @"|(?<a>\d{1,3}(?:\.\d{3})+|\d+),(?<b>\d{2})(?!\d)|(?<a>\d+)\.(?<b>\d{2})(?!\d))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AmountPattern();
}
