using System.Security.Claims;
using Insurance.Common.Auth;
using Microsoft.AspNetCore.Http.HttpResults;
using Notifications.Api.Contracts;
using Notifications.Api.Data;

namespace Notifications.Api.Endpoints;

/// <summary>The customer's inbox (API-CONTRACT.md section 7): messages newest first, read and unread.</summary>
public static class MessageEndpoints
{
    public static WebApplication MapMessageEndpoints(this WebApplication app)
    {
        var me = app.MapGroup("/api/v1/me/messages").WithTags("Customer").RequireAuthorization(CustomerAuth.Policy);
        me.MapGet("", List).WithName("ListMessages")
            .WithSummary("The customer's messages, newest first");
        me.MapPost("/{id:guid}/read", MarkRead).WithName("MarkMessageRead")
            .WithSummary("Mark a message read (idempotent)");
        me.MapDelete("/{id:guid}/read", MarkUnread).WithName("MarkMessageUnread")
            .WithSummary("Mark a message unread (idempotent)");
        return app;
    }

    internal static async Task<Ok<MessageList>> List(ClaimsPrincipal user, MessageStore store, CancellationToken ct) =>
        TypedResults.Ok(new MessageList(await store.ListAsync(user.CustomerId(), ct).ConfigureAwait(false)));

    internal static Task<Results<NoContent, ProblemHttpResult>> MarkRead(Guid id, ClaimsPrincipal user, MessageStore store, CancellationToken ct) =>
        SetReadAsync(id, read: true, user, store, ct);

    internal static Task<Results<NoContent, ProblemHttpResult>> MarkUnread(Guid id, ClaimsPrincipal user, MessageStore store, CancellationToken ct) =>
        SetReadAsync(id, read: false, user, store, ct);

    private static async Task<Results<NoContent, ProblemHttpResult>> SetReadAsync(Guid id, bool read, ClaimsPrincipal user, MessageStore store,
        CancellationToken ct) =>
        await store.SetReadAsync(user.CustomerId(), id, read, ct).ConfigureAwait(false)
            ? TypedResults.NoContent()
            : TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Message not found", detail: $"No message '{id}'.");
}
