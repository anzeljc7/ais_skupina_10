using System.Text.Json;

namespace Insurance.Events;

/// <summary>
/// One event of an application's log (Applications, table events) as it goes to Kafka: the event itself (id, type, time,
/// actor, payload as written) and what a reader needs without asking Applications: the owner (the customer's subject,
/// null for applications without one), the readable number, the status and processing step after the event, the
/// history text the customer sees (null for events the customer does not see) and the vehicle, if known.
/// </summary>
public sealed record ApplicationEvent(
    Guid Id,
    long Sequence,
    Guid ApplicationId,
    string Reference,
    string? Owner,
    string Type,
    DateTimeOffset OccurredAt,
    string Actor,
    string Status,
    string? Progress,
    string? Text,
    EventVehicle? Vehicle,
    JsonElement Payload);

/// <summary>The vehicle the customer knows the application by.</summary>
public sealed record EventVehicle(string Make, string Model, string Registration);

/// <summary>The topic and its message format: key is the application id (order per application), value is JSON (camelCase).</summary>
public static class ApplicationEvents
{
    public const string Topic = "application-events";
    public const int Partitions = 3;

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string Serialize(ApplicationEvent e) => JsonSerializer.Serialize(e, Json);

    public static ApplicationEvent Deserialize(string json) =>
        JsonSerializer.Deserialize<ApplicationEvent>(json, Json) ?? throw new JsonException("empty application event");
}
