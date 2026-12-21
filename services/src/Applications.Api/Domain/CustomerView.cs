namespace Applications.Api.Domain;

/// <summary>The cover the customer chose in the portal; the deductible (%) only for casco.</summary>
public sealed record Cover(string InsuranceType, int? Deductible)
{
    public const string Mtpl = "AO";
    public const string MtplAndCasco = "AO+KASKO";

    public static readonly IReadOnlySet<int> Deductibles = new HashSet<int> { 0, 1, 2 };

    public bool IsCasco => InsuranceType == MtplAndCasco;
}

/// <summary>
/// How the event log reads to the customer (frontend/mock/actions.md, section 4): history texts in the customer's
/// language and the last finished processing step. Events the customer does not see have no text.
/// </summary>
public static class CustomerView
{
    /// <summary>Processing steps Applications knows of; registri and pregled are not reported by the process.</summary>
    public static class Progress
    {
        public const string CaseFile = "spis";
        public const string Extraction = "podatki";
        public const string Vehicle = "vozilo";
    }

    /// <summary>History text of an event, or null if the customer does not see it.</summary>
    public static string? HistoryText(string eventType, int documentCount) => eventType switch
    {
        EventTypes.ApplicationSubmitted => $"Vloga oddana ({Documents(documentCount)})",
        EventTypes.CaseFileCreated => "Obdelava se je začela",
        EventTypes.ExtractedDataRecorded => "Podatki iz dokumentov prebrani",
        EventTypes.VehicleAssessmentRecorded => "Vozilo ocenjeno s fotografij",
        EventTypes.SupplementRequested => "Prosili smo vas za dopolnitev",
        EventTypes.SupplementReceived => "Dopolnitev poslana",
        EventTypes.OfferSent => "Ponudba pripravljena",
        EventTypes.OfferAccepted => "Ponudba sprejeta",
        EventTypes.PolicyIssued => "Polica izdana",
        EventTypes.ApplicationRejected => "Vloga zavrnjena",
        EventTypes.ApplicationClosed => "Vloga zaprta, ker dopolnitve nismo prejeli v roku",
        EventTypes.OfferExpired => "Ponudba je potekla",
        _ => null,
    };

    /// <summary>The status an event leaves the application in, or null for events that do not change it.</summary>
    public static string? StatusAfter(string eventType) => eventType switch
    {
        EventTypes.ApplicationSubmitted => ApplicationStatus.Submitted,
        EventTypes.CaseFileCreated or EventTypes.SupplementReceived => ApplicationStatus.InProgress,
        EventTypes.SupplementRequested => ApplicationStatus.AwaitingSupplement,
        EventTypes.OfferSent => ApplicationStatus.Offered,
        EventTypes.OfferAccepted => ApplicationStatus.Accepted,
        EventTypes.PolicyIssued => ApplicationStatus.Insured,
        EventTypes.ApplicationRejected => ApplicationStatus.Rejected,
        EventTypes.ApplicationClosed => ApplicationStatus.Closed,
        EventTypes.OfferExpired => ApplicationStatus.Expired,
        _ => null,
    };

    /// <summary>
    /// The last finished processing step after the given events, or null. Shown only while the application is being
    /// processed; a supplement starts the processing again from the case file.
    /// </summary>
    public static string? ProgressAfter(string status, IEnumerable<string> eventTypes)
    {
        if (status is not (ApplicationStatus.Submitted or ApplicationStatus.InProgress))
        {
            return null;
        }

        string? progress = null;
        foreach (var type in eventTypes)
        {
            progress = type switch
            {
                EventTypes.CaseFileCreated or EventTypes.SupplementReceived => Progress.CaseFile,
                EventTypes.ExtractedDataRecorded => Progress.Extraction,
                EventTypes.VehicleAssessmentRecorded => Progress.Vehicle,
                _ => progress,
            };
        }

        return progress;
    }

    /// <summary>"1 dokument", "2 dokumenta", "3 dokumenti", "5 dokumentov" (Slovenian dual and plural).</summary>
    public static string Documents(int n) => (n % 100) switch
    {
        1 => $"{n} dokument",
        2 => $"{n} dokumenta",
        3 or 4 => $"{n} dokumenti",
        _ => $"{n} dokumentov",
    };
}
