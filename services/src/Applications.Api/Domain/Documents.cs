using System.Security.Cryptography;
using System.Text;

namespace Applications.Api.Domain;

/// <summary>Kind and view of a document as the customer declared it; whether it is usable is for the agents to judge.</summary>
public sealed record DocumentSlot(string Kind, string? View);

/// <summary>Multipart part names (slots) accepted on a submission and what they mean.</summary>
public static class DocumentSlots
{
    private static readonly Dictionary<string, DocumentSlot> Slots = new(StringComparer.Ordinal)
    {
        ["vloga"] = new("vloga", null),
        ["prometno_dovoljenje"] = new("prometno_dovoljenje", null),
        ["potrdilo_o_skodnem_dogajanju"] = new("potrdilo_o_skodnem_dogajanju", null),
        ["foto_spredaj"] = new("fotografija", "spredaj"),
        ["foto_zadaj"] = new("fotografija", "zadaj"),
        ["foto_levo"] = new("fotografija", "levo"),
        ["foto_desno"] = new("fotografija", "desno"),
        ["foto_stevec"] = new("fotografija", "stevec"),
        ["sporocilo"] = new("sporocilo", null),
        ["priloga"] = new("priloga", null),
    };

    /// <summary>Slots that may also be sent as plain text form fields (the customer's text and messages).</summary>
    public static readonly IReadOnlySet<string> TextSlots = new HashSet<string>(StringComparer.Ordinal) { "vloga", "sporocilo" };

    public static IEnumerable<string> Names => Slots.Keys;

    public static bool TryGet(string slot, out DocumentSlot documentSlot) => Slots.TryGetValue(slot, out documentSlot!);

    public static readonly IReadOnlySet<string> MediaTypes =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "application/pdf", "image/jpeg", "image/png", "text/plain" };

    public const int MaxFileBytes = 10 * 1024 * 1024;

    public const long MaxRequestBytes = 50L * 1024 * 1024;
}

/// <summary>One uploaded file, already read into memory and hashed.</summary>
public sealed record UploadedDocument(string Slot, DocumentSlot Kind, string FileName, string MediaType, byte[] Content)
{
    public string Sha256 { get; } = Hashing.Sha256(Content);
}

/// <summary>Status of an application as the customer sees it (frontend/mock/actions.md, section 4).</summary>
public static class ApplicationStatus
{
    /// <summary>Submitted by the customer; the process has not opened the case file yet.</summary>
    public const string Submitted = "ODDANA";

    /// <summary>The process opened the case file (step "Ustvari spis vloge") or continues after a supplement.</summary>
    public const string InProgress = "V_OBRAVNAVI";

    /// <summary>The process asked the customer for a supplement and waits (R_dop).</summary>
    public const string AwaitingSupplement = "CAKA_DOPOLNITEV";

    /// <summary>The offer was sent; the process waits for the customer's acceptance or 30 days.</summary>
    public const string Offered = "PONUDBA";

    /// <summary>The customer accepted the offer; the policy is being issued.</summary>
    public const string Accepted = "SPREJETA";

    /// <summary>The policy is issued (end event E_sklenjeno).</summary>
    public const string Insured = "SKLENJENO";

    /// <summary>The technician rejected the application as invalid (E_zavrnjena).</summary>
    public const string Rejected = "ZAVRNJENA";

    /// <summary>No supplement within 7 days (E_zaprta).</summary>
    public const string Closed = "ZAPRTA";

    /// <summary>The offer was not accepted within 30 days (E_potekla).</summary>
    public const string Expired = "POTEKLA";
}

public static class EventTypes
{
    public const string ApplicationSubmitted = nameof(ApplicationSubmitted);
    public const string CaseFileCreated = nameof(CaseFileCreated);
    public const string SupplementReceived = nameof(SupplementReceived);
    public const string ExtractedDataRecorded = nameof(ExtractedDataRecorded);
    public const string VehicleAssessmentRecorded = nameof(VehicleAssessmentRecorded);
    public const string SupplementRequested = nameof(SupplementRequested);
    public const string OfferSent = nameof(OfferSent);
    public const string OfferAccepted = nameof(OfferAccepted);
    public const string PolicyIssued = nameof(PolicyIssued);
    public const string ApplicationRejected = nameof(ApplicationRejected);
    public const string ApplicationClosed = nameof(ApplicationClosed);
    public const string OfferExpired = nameof(OfferExpired);
    public const string ReviewOverdue = nameof(ReviewOverdue);
}

public static class Hashing
{
    public static string Sha256(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

    public static string Sha256(string text) => Sha256(Encoding.UTF8.GetBytes(text));

    /// <summary>
    /// Fingerprint of a submission: the same idempotency key with the same fingerprint is a replay, with a different
    /// one a conflict. Order of the parts does not matter.
    /// </summary>
    public static string Submission(IEnumerable<UploadedDocument> documents, string? externalReference, Cover? cover = null,
        string? customerNumber = null, DateOnly? applicationDate = null) =>
        Sha256(string.Join('\n', documents
            .Select(d => $"{d.Slot}|{d.FileName}|{d.MediaType}|{d.Sha256}")
            .Order(StringComparer.Ordinal)
            .Append($"externalReference={externalReference}")
            // only when given, so fingerprints of submissions without them stay as they were
            .Concat(cover is null ? [] : [$"insurance={cover.InsuranceType}|{cover.Deductible}"])
            .Concat(customerNumber is null ? [] : [$"customerNumber={customerNumber}"])
            .Concat(applicationDate is { } date ? [$"applicationDate={date:yyyy-MM-dd}"] : [])));
}
