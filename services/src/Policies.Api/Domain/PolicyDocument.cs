using System.Globalization;
using Insurance.Common;
using Insurance.Documents;
using Policies.Api.Contracts;

namespace Policies.Api.Domain;

/// <summary>The policy as a PDF for the customer (polica-POL-....pdf).</summary>
public static class PolicyDocument
{
    public static byte[] Render(PolicyResponse policy)
    {
        var casco = policy.InsuranceType == "AO+KASKO";
        return CustomerDocument.Render($"Zavarovalna polica {policy.Number}",
            $"Izdana {SlovenianFormat.Date(DateOnly.FromDateTime(policy.IssuedAt.UtcDateTime))} · na podlagi ponudbe {policy.OfferNumber}",
            column =>
            {
                column.Heading("Zavarovanje");
                var facts = new List<(string, string)>();
                if (!string.IsNullOrWhiteSpace(policy.Customer?.Name))
                {
                    facts.Add(("Zavarovalec", policy.Customer.Name));
                }

                if (policy.Vehicle is { } v && (v.Make is { Length: > 0 } || v.Registration is { Length: > 0 }))
                {
                    facts.Add(("Vozilo", string.Join(", ", new[] { $"{v.Make} {v.Model}".Trim(), v.Registration ?? "" }.Where(s => s.Length > 0))));
                }

                facts.Add(("Kritje", casco
                    ? $"obvezno avtomobilsko zavarovanje (AO) in kasko, franšiza {policy.Deductible} %"
                    : "obvezno avtomobilsko zavarovanje (AO)"));
                facts.Add(("Zavarovalna doba",
                    $"od 0.00 ure dne {SlovenianFormat.Date(policy.ValidFrom)} do 24.00 ure dne {SlovenianFormat.Date(policy.ValidTo)}"));
                column.Facts(facts);

                column.Heading("Letna premija");
                var amounts = new List<(string, string)> { ("Obvezno zavarovanje (AO)", Money(policy.Mtpl)) };
                if (casco)
                {
                    amounts.Add(("Kasko", Money(policy.Casco)));
                }

                amounts.Add(("Skupaj", Money(policy.Total)));
                column.Facts(amounts, lastIsTotal: true);

                column.Note($"Polica je izdana na podlagi sprejete ponudbe {policy.OfferNumber}. Premija je izračunana po tarifi {policy.Tariff}. " +
                            "Polico shranite; dostopna je tudi v portalu Moj AIS.");
            });
    }

    private static string Money(string amount) => SlovenianFormat.Money(decimal.Parse(amount, CultureInfo.InvariantCulture));
}
