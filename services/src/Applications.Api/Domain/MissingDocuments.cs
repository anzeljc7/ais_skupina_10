using Applications.Api.Contracts;

namespace Applications.Api.Domain;

/// <summary>
/// What the process asks the customer for. The intake agent reports missing documents as codes (extraction
/// <c>missing</c>: potrdilo, fotografija_zadaj, ...); the customer uploads into slots, so each code becomes a slot with
/// a label in the customer's language and a reason (labels as in frontend/portal labels.ts).
/// </summary>
public static class MissingDocuments
{
    public const int MaxRounds = 3;

    /// <summary>Days the customer has for a supplement (timer B_7dni).</summary>
    public static readonly TimeSpan Deadline = TimeSpan.FromDays(7);

    private static readonly Dictionary<string, string> PhotoLabels = new(StringComparer.Ordinal)
    {
        ["spredaj"] = "Fotografija spredaj",
        ["zadaj"] = "Fotografija zadaj",
        ["levo"] = "Fotografija levo",
        ["desno"] = "Fotografija desno",
        ["stevec"] = "Fotografija števec km",
    };

    /// <summary>A code of the agent (or a slot name) as a slot; an unknown code is an attachment with the code as reason.</summary>
    public static MissingDocument Map(string code)
    {
        var key = code.Trim().ToLowerInvariant();
        switch (key)
        {
            case "potrdilo" or "potrdilo_o_skodnem_dogajanju":
                return new("potrdilo_o_skodnem_dogajanju", "Potrdilo o škodnem dogajanju", "ni priloženo");
            case "prometno_dovoljenje":
                return new("prometno_dovoljenje", "Prometno dovoljenje", "ni priloženo");
        }

        foreach (var prefix in new[] { "fotografija_", "foto_" })
        {
            if (key.StartsWith(prefix, StringComparison.Ordinal) && PhotoLabels.TryGetValue(key[prefix.Length..], out var label))
            {
                return new("foto_" + key[prefix.Length..], label, "ni priložena");
            }
        }

        return new("priloga", "Priloga", code.Trim());
    }

    /// <summary>One entry per slot (the portal uploads by slot); unknown codes share the attachment slot with all their reasons.</summary>
    public static IReadOnlyList<MissingDocument> Map(IEnumerable<string> codes) =>
        codes.Where(c => !string.IsNullOrWhiteSpace(c)).Select(Map)
            .GroupBy(m => m.Slot, StringComparer.Ordinal)
            .Select(g => g.First() with { Reason = string.Join(", ", g.Select(m => m.Reason).Distinct(StringComparer.Ordinal)) })
            .ToList();

    /// <summary>The request's text: the technician's comment, else a sentence about what is missing.</summary>
    public static string Message(IReadOnlyList<MissingDocument> missing, string? comment)
    {
        if (!string.IsNullOrWhiteSpace(comment))
        {
            return comment.Trim();
        }

        if (missing.Count > 0 && missing.All(m => m.Slot == "potrdilo_o_skodnem_dogajanju"))
        {
            return "Za izračun premije potrebujemo še potrdilo o škodnem dogajanju vaše dosedanje zavarovalnice. " +
                   "Brez njega bi veljal začetni premijski razred 14.";
        }

        if (missing.Count > 0 && missing.All(m => m.Slot.StartsWith("foto_", StringComparison.Ordinal)))
        {
            return "Za kasko potrebujemo še fotografije vozila, navedene spodaj.";
        }

        return "Za nadaljevanje obdelave potrebujemo še dokumente, navedene spodaj.";
    }
}
