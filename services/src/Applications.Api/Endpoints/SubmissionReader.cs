using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Applications.Api.Domain;

namespace Applications.Api.Endpoints;

/// <summary>Reads and validates a multipart submission: parts named by slot, files or (for vloga, sporocilo) text.</summary>
internal static partial class SubmissionReader
{
    public const string IdempotencyHeader = "Idempotency-Key";
    public const string ActorHeader = "X-Actor";

    public sealed record Submission(string IdempotencyKey, TestFields Test, Cover? Cover, IReadOnlyList<UploadedDocument> Documents);

    /// <summary>
    /// What only a test application (internal route) states itself: the test case id, the customer's number and the date
    /// of the application. For a customer the number comes from the token and the date is the day of the submission.
    /// </summary>
    public sealed record TestFields(string? ExternalReference = null, string? CustomerNumber = null, DateOnly? ApplicationDate = null);

    /// <summary>
    /// Internal: a submission on the internal route, with the optional fields of a test application (TestFields).
    /// Customer: a submission from the portal; the cover (insuranceType, deductible) and the registration document are required.
    /// Supplement: documents for the next round.
    /// </summary>
    public enum Kind
    {
        Internal,
        Customer,
        Supplement,
    }

    private const string InsuranceTypeField = "insuranceType";
    private const string DeductibleField = "deductible";

    /// <summary>Returns the submission, or validation errors, or TooLarge when the body exceeds the limits.</summary>
    public static async Task<(Submission? Submission, Dictionary<string, string[]> Errors, bool TooLarge)> ReadAsync(
        HttpRequest request, Kind kind, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        var key = request.Headers[IdempotencyHeader].ToString();
        if (string.IsNullOrWhiteSpace(key) || key.Length > 200)
        {
            errors[IdempotencyHeader] = ["header is required (1 to 200 characters)"];
        }

        if (!request.HasFormContentType || request.ContentType?.StartsWith("multipart/form-data", StringComparison.OrdinalIgnoreCase) != true)
        {
            errors["body"] = ["multipart/form-data is required; part names are document slots: " + string.Join(", ", DocumentSlots.Names)];
            return (null, errors, false);
        }

        IFormCollection form;
        try
        {
            form = await request.ReadFormAsync(ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is InvalidDataException or BadHttpRequestException)
        {
            return (null, errors, true);
        }

        var documents = new List<UploadedDocument>();
        var test = new TestFields();
        var cover = kind == Kind.Customer ? ReadCover(form, errors) : null;
        foreach (var field in form)
        {
            if (kind == Kind.Customer && field.Key is InsuranceTypeField or DeductibleField)
            {
                continue;
            }

            if (kind == Kind.Internal && ReadTestField(field.Key, field.Value.ToString().Trim(), errors, ref test))
            {
                continue;
            }

            if (!DocumentSlots.TextSlots.Contains(field.Key) || !DocumentSlots.TryGet(field.Key, out var slot))
            {
                errors[field.Key] = ["unknown field; text is accepted only for " + string.Join(", ", DocumentSlots.TextSlots)];
                continue;
            }

            foreach (var text in field.Value)
            {
                if (!string.IsNullOrWhiteSpace(text))
                {
                    documents.Add(new UploadedDocument(field.Key, slot, $"{field.Key}.txt", "text/plain; charset=utf-8",
                        Encoding.UTF8.GetBytes(text)));
                }
            }
        }

        foreach (var file in form.Files)
        {
            var name = file.Name;
            if (!DocumentSlots.TryGet(name, out var slot))
            {
                errors[name] = ["unknown document slot; use one of " + string.Join(", ", DocumentSlots.Names)];
                continue;
            }

            var mediaType = (file.ContentType ?? "").Split(';')[0].Trim().ToLowerInvariant();
            if (!DocumentSlots.MediaTypes.Contains(mediaType))
            {
                errors[name] = [$"media type '{mediaType}' is not accepted; use " + string.Join(", ", DocumentSlots.MediaTypes)];
                continue;
            }

            if (file.Length is 0 or > DocumentSlots.MaxFileBytes)
            {
                errors[name] = [$"file must have 1 byte to {DocumentSlots.MaxFileBytes / (1024 * 1024)} MB"];
                continue;
            }

            var content = new byte[file.Length];
            await using (var stream = file.OpenReadStream())
            {
                await stream.ReadExactlyAsync(content, ct).ConfigureAwait(false);
            }

            documents.Add(new UploadedDocument(name, slot, FileName(file.FileName, name), mediaType == "text/plain"
                ? "text/plain; charset=utf-8" : mediaType, content));
        }

        if (documents.Count == 0 && errors.Count == 0)
        {
            errors["body"] = ["at least one document is required"];
        }

        if (kind == Kind.Customer && documents.All(d => d.Slot != "prometno_dovoljenje") && !errors.ContainsKey("prometno_dovoljenje"))
        {
            errors["prometno_dovoljenje"] = ["the registration document is required"];
        }

        return errors.Count > 0 ? (null, errors, false) : (new Submission(key, test, cover, documents), errors, false);
    }

    /// <summary>False if the field is not one of a test application's.</summary>
    private static bool ReadTestField(string name, string value, Dictionary<string, string[]> errors, ref TestFields test)
    {
        switch (name)
        {
            case "externalReference":
                test = test with { ExternalReference = value };
                if (value.Length is 0 or > 100)
                {
                    errors[name] = ["1 to 100 characters"];
                }

                return true;
            case "customerNumber":
                test = test with { CustomerNumber = value };
                if (value.Length is 0 or > 50)
                {
                    errors[name] = ["1 to 50 characters"];
                }

                return true;
            case "applicationDate":
                if (DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                {
                    test = test with { ApplicationDate = date };
                }
                else
                {
                    errors[name] = ["a date, e.g. 2026-11-16"];
                }

                return true;
            default:
                return false;
        }
    }

    /// <summary>insuranceType AO or AO+KASKO; deductible 0, 1 or 2 for casco (ignored for AO, where it does not apply).</summary>
    private static Cover? ReadCover(IFormCollection form, Dictionary<string, string[]> errors)
    {
        var type = form[InsuranceTypeField].ToString().Trim();
        if (type is not (Cover.Mtpl or Cover.MtplAndCasco))
        {
            errors[InsuranceTypeField] = [$"is required: {Cover.Mtpl} or {Cover.MtplAndCasco}"];
            return null;
        }

        if (type == Cover.Mtpl)
        {
            return new Cover(type, null);
        }

        var deductible = form[DeductibleField].ToString().Trim();
        if (!int.TryParse(deductible, NumberStyles.None, CultureInfo.InvariantCulture, out var percent)
            || !Cover.Deductibles.Contains(percent))
        {
            errors[DeductibleField] = ["is required for casco: 0, 1 or 2 (%)"];
            return null;
        }

        return new Cover(type, percent);
    }

    /// <summary>The caller (stranka, camunda, agent-intake, ...); "anonymous" if not given. Later it comes from the token.</summary>
    public static string Actor(HttpRequest request)
    {
        var actor = request.Headers[ActorHeader].ToString();
        return ActorPattern().IsMatch(actor) ? actor : "anonymous";
    }

    private static string FileName(string? fileName, string slot)
    {
        var name = Path.GetFileName(fileName ?? "").Trim();
        return name.Length is > 0 and <= 200 ? name : slot;
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,63}$")]
    private static partial Regex ActorPattern();
}
