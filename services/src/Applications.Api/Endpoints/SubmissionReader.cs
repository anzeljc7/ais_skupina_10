using System.Text;
using System.Text.RegularExpressions;
using Applications.Api.Domain;

namespace Applications.Api.Endpoints;

/// <summary>Reads and validates a multipart submission: parts named by slot, files or (for vloga, sporocilo) text.</summary>
internal static partial class SubmissionReader
{
    public const string IdempotencyHeader = "Idempotency-Key";
    public const string ActorHeader = "X-Actor";

    public sealed record Submission(string IdempotencyKey, string? ExternalReference, IReadOnlyList<UploadedDocument> Documents);

    /// <summary>Returns the submission, or validation errors, or TooLarge when the body exceeds the limits.</summary>
    public static async Task<(Submission? Submission, Dictionary<string, string[]> Errors, bool TooLarge)> ReadAsync(
        HttpRequest request, bool allowExternalReference, CancellationToken ct)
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
        string? externalReference = null;
        foreach (var field in form)
        {
            if (field.Key == "externalReference" && allowExternalReference)
            {
                externalReference = field.Value.ToString().Trim();
                if (externalReference.Length is 0 or > 100)
                {
                    errors["externalReference"] = ["1 to 100 characters"];
                }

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

        return errors.Count > 0 ? (null, errors, false) : (new Submission(key, externalReference, documents), errors, false);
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
