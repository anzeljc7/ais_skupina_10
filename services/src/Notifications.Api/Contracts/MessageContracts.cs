namespace Notifications.Api.Contracts;

// The customer's inbox (API-CONTRACT.md section 7; frontend/portal models.ts Message).

/// <summary>A message to the customer about one of its applications; kind decides the button in the portal.</summary>
public sealed record Message(Guid Id, DateTimeOffset At, Guid ApplicationId, string Kind, bool Read, string Subject, string Body);

public sealed record MessageList(IReadOnlyList<Message> Items);

public static class MessageKinds
{
    public const string Supplement = "supplement";
    public const string Offer = "offer";
    public const string Policy = "policy";
    public const string Rejection = "rejection";
    public const string Closed = "closed";
    public const string Expired = "expired";
}
