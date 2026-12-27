using System.Text.Json;

namespace Applications.Api.Contracts;

/// <summary>
/// The application (spis vloge) with its documents' metadata; document contents are fetched separately. Reference is the
/// readable number for the customer; owner (the customer's subject) and the cover are null for internal submissions.
/// CustomerNumber is the customer's number at the insurer (null for a new customer) and ApplicationDate the day of the
/// submission in Slovenia: the process takes both from here, because they are not in the documents the agent reads.
/// </summary>
public sealed record ApplicationResponse(
    Guid Id,
    string Reference,
    string? ExternalReference,
    string? Owner,
    string? CustomerNumber,
    string? InsuranceType,
    int? Deductible,
    string Status,
    DateTimeOffset CreatedAt,
    DateOnly ApplicationDate,
    DateTimeOffset? CaseFileCreatedAt,
    IReadOnlyList<DocumentResponse> Documents,
    int? ExtractionVersion,
    int? VehicleAssessmentVersion);

/// <summary>
/// Document metadata. Round is 0 for the submission and n for the n-th supplement. Kind is vloga, prometno_dovoljenje,
/// potrdilo_o_skodnem_dogajanju, fotografija, sporocilo or priloga; view (photos only) is spredaj, zadaj, levo, desno or stevec.
/// </summary>
public sealed record DocumentResponse(
    Guid Id,
    int Round,
    string Kind,
    string? View,
    string FileName,
    string MediaType,
    int SizeBytes,
    string Sha256,
    string ContentUrl);

public sealed record DocumentListResponse(IReadOnlyList<DocumentResponse> Items);

public sealed record ApplicationSummary(Guid Id, string? ExternalReference, string Status, DateTimeOffset CreatedAt);

public sealed record ApplicationListResponse(IReadOnlyList<ApplicationSummary> Items);

/// <summary>One event of the log. Sequence orders events across all applications; applicationVersion counts 1, 2, 3 ... within one.</summary>
public sealed record EventResponse(
    long Sequence,
    int ApplicationVersion,
    string Type,
    DateTimeOffset OccurredAt,
    string Actor,
    JsonElement Payload);

public sealed record EventListResponse(IReadOnlyList<EventResponse> Items);
