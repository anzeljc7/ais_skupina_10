using System.Text.Json;

namespace Applications.Api.Contracts;

// Fields are nullable: null means the agent could not read the value ("manjka"). The extraction has the same shape as
// the process variable `application` (camunda/README.md), the assessment is a superset of `assessment`.

/// <summary>Data the intake agent extracted from the application text, registration document and claims certificate.</summary>
public sealed record ExtractionRequest(
    DateOnly? ApplicationDate,
    ExtractedCustomer? Customer,
    ExtractedVehicle? Vehicle,
    ExtractedInsurance? Insurance,
    ExtractedCertificate? Certificate,
    IReadOnlyList<string>? Missing,
    decimal? Confidence);

public sealed record ExtractedCustomer(string? Id, string? Name, DateOnly? BirthDate, DateOnly? LicenseDate);

public sealed record ExtractedVehicle(string? Registration, string? Vin, string? Make, string? Model, DateOnly? FirstRegistration,
    int? PowerKw, int? Km);

/// <summary>Type is AO or AO+KASKO.</summary>
public sealed record ExtractedInsurance(string? Type, int? Deductible);

public sealed record ExtractedCertificate(int? PremiumClass, int? Claims5Years, bool? Foreign);

/// <summary>What the vehicle assessment agent read from the five required photos (casco).</summary>
public sealed record VehicleAssessmentRequest(
    PhotoReadings? Readings,
    IReadOnlyList<Damage>? Damages,
    string? Condition,
    IReadOnlyList<string>? MissingViews,
    IReadOnlyList<string>? UnusableViews,
    decimal? Value,
    bool? PhotoRegistrationMatch,
    decimal? KmDeviation,
    decimal? Confidence);

public sealed record PhotoReadings(string? Registration, int? Km);

/// <summary>One detected damage; documentId points to the photo it was seen on.</summary>
public sealed record Damage(string? Part, string? Type, string? Severity, Guid? DocumentId);

/// <summary>Answer to a write: the current version, and whether this write created it (false: same content as before).</summary>
public sealed record RecordWriteResponse(int Version, bool Changed, DateTimeOffset CreatedAt);

/// <summary>A stored version of a record, with the data exactly as written.</summary>
public sealed record RecordResponse(int Version, DateTimeOffset CreatedAt, string Actor, JsonElement Data);
