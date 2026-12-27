using Insurance.Common;
using Insurance.Common.Auth;
using Insurance.Common.Data;
using Insurance.Common.Health;
using Insurance.Common.Process;
using Offers.Api.Data;
using Offers.Api.Endpoints;
using Offers.Api.Integration;

if (HealthProbe.Requested(args))
{
    return await HealthProbe.RunAsync();
}

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddServiceDatabase("Offers", OffersSchema.Scripts);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<OfferStore>();

// the customer's token on /api/v1/me (Keycloak, client customer-portal, audience offers)
builder.Services.AddCustomerAuthentication(audience: "offers");

// the acceptance goes to the process (message offer-accepted) and, best effort, to Applications
builder.Services.AddProcessMessages();
builder.Services.AddHttpClient(ApplicationsMilestones.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(5));
builder.Services.AddSingleton<IApplicationsMilestones, ApplicationsMilestones>();

builder.Services.AddApiDocs("Offers API",
    "Offers (ponudbe): step *Sestavi in preveri ponudbo* composes the offer from the premium record and the justification " +
    "agent's text and checks it (parts add up to the total, every amount in the justification comes from the premium record, " +
    "else a neutral template). One offer per application, numbered PON-yyyy-nnnn, valid 30 days.\n\n" +
    "Routes under `/api/v1/me` are the customer's (portal): accepting the offer and its PDF; they need the customer's " +
    "access token and show only the customer's own offers.");
builder.Services.AddProblemDetails();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();

app.MapApiDocs("Offers API");
app.MapHealthEndpoints();
app.MapOfferEndpoints();

await app.RunAsync();
return 0;
