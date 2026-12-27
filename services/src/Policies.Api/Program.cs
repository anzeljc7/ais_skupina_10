using Insurance.Common;
using Insurance.Common.Auth;
using Insurance.Common.Data;
using Insurance.Common.Health;
using Policies.Api.Data;
using Policies.Api.Endpoints;
using Policies.Api.Integration;

if (HealthProbe.Requested(args))
{
    return await HealthProbe.RunAsync();
}

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddServiceDatabase("Policies", PoliciesSchema.Scripts);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<PolicyStore>();

// the customer's token on /api/v1/me (Keycloak, client customer-portal, audience policies)
builder.Services.AddCustomerAuthentication(audience: "policies");

// the accepted offer is read from Offers
builder.Services.AddHttpClient(OffersClient.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(10));
builder.Services.AddSingleton<IOffersClient, OffersClient>();

builder.Services.AddApiDocs("Policies API",
    "Policies (police): step *Izdaj polico* issues the policy for the application's accepted offer, read from Offers. " +
    "One policy per application, numbered POL-yyyy-nnnn, valid from the day after issue for one year.\n\n" +
    "The route under `/api/v1/me` is the customer's (portal): the policy as PDF; it needs the customer's access token.");
builder.Services.AddProblemDetails();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();

app.MapApiDocs("Policies API");
app.MapHealthEndpoints();
app.MapPolicyEndpoints();

await app.RunAsync();
return 0;
