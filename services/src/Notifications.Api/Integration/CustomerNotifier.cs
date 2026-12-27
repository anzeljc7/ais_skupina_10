using Insurance.Events;
using Microsoft.AspNetCore.SignalR;
using Notifications.Api.Contracts;
using Notifications.Api.Data;
using Notifications.Api.Domain;
using Notifications.Api.Hubs;

namespace Notifications.Api.Integration;

/// <summary>
/// Handles one application event: stores the customer's message and marks the event handled (one transaction), then
/// sends the live events to the customer's connections. A repeated event changes nothing and sends nothing. A live
/// event that cannot be sent is lost on purpose: SignalR keeps nothing, the portal reads the state again on reconnect.
/// </summary>
public sealed partial class CustomerNotifier(MessageStore store, IHubContext<CustomerHub> hub, ILogger<CustomerNotifier> logger)
{
    public async Task HandleAsync(ApplicationEvent e, CancellationToken ct)
    {
        if (CustomerNotices.For(e) is not { } notice)
        {
            return;
        }

        var message = notice.Message is { } m
            ? new Message(Guid.CreateVersion7(), e.OccurredAt, e.ApplicationId, m.Kind, Read: false, m.Subject, m.Body)
            : null;
        if (!await store.RecordAsync(e.Id, e.ApplicationId, e.Owner, message, ct).ConfigureAwait(false))
        {
            return;
        }

        var customer = hub.Clients.Group(CustomerHub.Group(e.Owner!));
        try
        {
            if (notice.Live is { } live)
            {
                await customer.SendAsync(live.Name, live.Content, ct).ConfigureAwait(false);
            }

            if (message is not null)
            {
                await customer.SendAsync(HubEvents.MessageReceived, message, ct).ConfigureAwait(false);
            }
        }
        catch (Exception x) when (x is not OperationCanceledException)
        {
            LogNotSent(logger, e.Type, e.ApplicationId, x.Message);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Live event for {Type} of {ApplicationId} not sent: {Reason}")]
    private static partial void LogNotSent(ILogger logger, string type, Guid applicationId, string reason);
}
