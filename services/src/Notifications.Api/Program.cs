using Insurance.Common;
using Insurance.Common.Auth;
using Insurance.Common.Data;
using Insurance.Common.Health;
using Notifications.Api.Data;
using Notifications.Api.Endpoints;
using Notifications.Api.Hubs;
using Notifications.Api.Integration;

if (HealthProbe.Requested(args))
{
    return await HealthProbe.RunAsync();
}

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddServiceDatabase("Notifications", NotificationsSchema.Scripts);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<MessageStore>();

// application events from Kafka (topic application-events, written by Applications) become messages and live events
builder.Services.AddSingleton<CustomerNotifier>();
builder.Services.AddHostedService<EventConsumer>();

// the customer's token (Keycloak, client customer-portal, audience notifications); on the hub also in the query
builder.Services.AddCustomerAuthentication(audience: "notifications", hubPath: CustomerHub.Path);
builder.Services.AddSignalR();

builder.Services.AddApiDocs("Notifications API",
    "Messages to the customer and live events for the customer portal, made from the application events Applications " +
    "publishes on Kafka (topic `application-events`).\n\n" +
    "Routes under `/api/v1/me` need the customer's access token and show only the customer's own messages. " +
    "The SignalR hub `/hubs/customer` sends the customer's live events (ApplicationUpdated, SupplementRequested, OfferReady, " +
    "PolicyIssued, ApplicationRejected, ApplicationClosed, OfferExpired, MessageReceived); the browser passes the token " +
    "in the query parameter `access_token`.");
builder.Services.AddProblemDetails();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();

app.MapApiDocs("Notifications API");
app.MapHealthEndpoints();
app.MapMessageEndpoints();
app.MapHub<CustomerHub>(CustomerHub.Path);

await app.RunAsync();
return 0;
