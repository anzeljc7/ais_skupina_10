using System.Globalization;
using Insurance.Common;
using Insurance.Documents;
using Offers.Api.Contracts;

namespace Offers.Api.Domain;

/// <summary>The offer as a PDF for the customer (ponudba-PON-....pdf).</summary>
public static class OfferDocument
{
    public static string FileName(string number) => $"ponudba-{number}.pdf";

    public static byte[] Render(OfferResponse offer)
    {
        var customerName = offer.Customer?.Name;
        var casco = offer.InsuranceType == "AO+KASKO";
        return CustomerDocument.Render($"Ponudba {offer.Number}",
            $"Pripravljena {SlovenianFormat.Date(DateOnly.FromDateTime(offer.CreatedAt.UtcDateTime))} · velja do {SlovenianFormat.Date(offer.ValidUntil)}",
            column =>
            {
                column.Heading("Zavarovanje");
                var facts = new List<(string, string)>();
                if (!string.IsNullOrWhiteSpace(customerName))
                {
                    facts.Add(("Zavarovalec", customerName));
                }

                if (offer.Vehicle is { } v && (v.Make is { Length: > 0 } || v.Registration is { Length: > 0 }))
                {
                    facts.Add(("Vozilo", string.Join(", ", new[] { $"{v.Make} {v.Model}".Trim(), v.Registration ?? "" }.Where(s => s.Length > 0))));
                }

                facts.Add(("Kritje", casco
                    ? $"obvezno avtomobilsko zavarovanje (AO) in kasko, franšiza {offer.Deductible} %"
                    : "obvezno avtomobilsko zavarovanje (AO)"));
                facts.Add(("Obdobje", "eno leto od izdaje police"));
                column.Facts(facts);

                column.Heading("Letna premija");
                var amounts = new List<(string, string)> { ("Obvezno zavarovanje (AO)", Money(offer.Mtpl)) };
                if (casco)
                {
                    amounts.Add(("Kasko", Money(offer.Casco)));
                }

                amounts.Add(("Skupaj", Money(offer.Total)));
                column.Facts(amounts, lastIsTotal: true);

                column.Heading("Kaj smo upoštevali");
                column.Bullets(offer.Considered);

                column.Heading("Utemeljitev");
                column.Paragraph(offer.Justification);

                column.Note($"Ponudbo sprejmete v portalu Moj AIS do {SlovenianFormat.Date(offer.ValidUntil)}. Ponudba ni zavarovalna " +
                            "polica: zavarovanje začne veljati z izdajo police, ki jo prejmete po sprejemu ponudbe. " +
                            $"Izračun po tarifi {offer.Tariff}, pravila odločanja {offer.RulesVersion}.");
            });
    }

    private static string Money(string amount) => SlovenianFormat.Money(decimal.Parse(amount, CultureInfo.InvariantCulture));
}
