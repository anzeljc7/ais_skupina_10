using Insurance.Common.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Notifications.Api.Hubs;

/// <summary>
/// Live events for the signed-in customer (server to client only; the customer's actions stay REST calls). Each
/// connection joins the group of its customer, so an event reaches only the owner of the application. Events are not
/// kept: after reconnecting the portal reads applications and messages again.
/// </summary>
[Authorize(Policy = CustomerAuth.Policy)]
public sealed class CustomerHub : Hub
{
    public const string Path = "/hubs/customer";

    public static string Group(string customer) => $"customer:{customer}";

    public override async Task OnConnectedAsync()
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, Group(Context.User!.CustomerId())).ConfigureAwait(false);
        await base.OnConnectedAsync().ConfigureAwait(false);
    }
}
