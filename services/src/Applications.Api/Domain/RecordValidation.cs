using Applications.Api.Contracts;

namespace Applications.Api.Domain;

public static class RecordKinds
{
    public const string Extraction = "extraction";
    public const string VehicleAssessment = "vehicle_assessment";
}

/// <summary>Checks the form of agent records; whether the values are right is measured by the evaluation, not here.</summary>
public static class RecordValidation
{
    public static readonly IReadOnlySet<string> InsuranceTypes = new HashSet<string>(StringComparer.Ordinal) { "AO", "AO+KASKO" };

    public static readonly IReadOnlySet<string> Conditions = new HashSet<string>(StringComparer.Ordinal) { "odlicno", "dobro", "slabse" };

    public static readonly IReadOnlySet<string> Views =
        new HashSet<string>(StringComparer.Ordinal) { "spredaj", "zadaj", "levo", "desno", "stevec" };

    public static Dictionary<string, string[]> Validate(ExtractionRequest? r)
    {
        var errors = new Dictionary<string, string[]>();
        if (r is null)
        {
            errors["body"] = ["a JSON body is required"];
            return errors;
        }

        Confidence(errors, "confidence", r.Confidence);
        if (r.Missing is null)
        {
            errors["missing"] = ["required (empty list when nothing is missing)"];
        }
        else if (r.Missing.Any(string.IsNullOrWhiteSpace))
        {
            errors["missing"] = ["items must not be empty"];
        }

        if (r.Vehicle is { PowerKw: <= 0 })
        {
            errors["vehicle.powerKw"] = ["must be positive"];
        }

        if (r.Vehicle is { Km: < 0 })
        {
            errors["vehicle.km"] = ["must not be negative"];
        }

        if (r.Insurance?.Type is { } type && !InsuranceTypes.Contains(type))
        {
            errors["insurance.type"] = ["AO or AO+KASKO"];
        }

        if (r.Insurance is { Deductible: < 0 })
        {
            errors["insurance.deductible"] = ["must not be negative"];
        }

        if (r.Certificate is { PremiumClass: < 1 or > 20 })
        {
            errors["certificate.premiumClass"] = ["1 to 20"];
        }

        if (r.Certificate is { Claims5Years: < 0 })
        {
            errors["certificate.claims5Years"] = ["must not be negative"];
        }

        return errors;
    }

    public static Dictionary<string, string[]> Validate(VehicleAssessmentRequest? r)
    {
        var errors = new Dictionary<string, string[]>();
        if (r is null)
        {
            errors["body"] = ["a JSON body is required"];
            return errors;
        }

        Confidence(errors, "confidence", r.Confidence);
        if (r.Condition is { } condition && !Conditions.Contains(condition))
        {
            errors["condition"] = ["one of " + string.Join(", ", Conditions)];
        }

        foreach (var (name, views) in new[] { ("missingViews", r.MissingViews), ("unusableViews", r.UnusableViews) })
        {
            if (views is not null && views.Any(v => !Views.Contains(v)))
            {
                errors[name] = ["views are " + string.Join(", ", Views)];
            }
        }

        if (r.Damages is not null && r.Damages.Any(d => d is null || string.IsNullOrWhiteSpace(d.Part) || string.IsNullOrWhiteSpace(d.Type)
                || string.IsNullOrWhiteSpace(d.Severity)))
        {
            errors["damages"] = ["each damage needs part, type and severity"];
        }

        if (r.Value is < 0)
        {
            errors["value"] = ["must not be negative"];
        }

        if (r.KmDeviation is < 0)
        {
            errors["kmDeviation"] = ["must not be negative"];
        }

        if (r.Readings is { Km: < 0 })
        {
            errors["readings.km"] = ["must not be negative"];
        }

        return errors;
    }

    private static void Confidence(Dictionary<string, string[]> errors, string field, decimal? value)
    {
        if (value is null or < 0 or > 1)
        {
            errors[field] = ["required, 0 to 1"];
        }
    }
}
