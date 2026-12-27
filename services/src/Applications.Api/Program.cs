using Applications.Api.Data;
using Applications.Api.Domain;
using Applications.Api.Endpoints;
using Applications.Api.Integration;
using Insurance.Common;
using Insurance.Common.Auth;
using Insurance.Common.Data;
using Insurance.Common.Health;
using Insurance.Common.Process;
using Insurance.Events;
using Microsoft.AspNetCore.Http.Features;

if (HealthProbe.Requested(args))
{
    return await HealthProbe.RunAsync();
}

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddServiceDatabase("Applications", ApplicationsSchema.Scripts);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ApplicationStore>();
builder.Services.AddSingleton<RecordStore>();
builder.Services.AddSingleton<CustomerStore>();
builder.Services.AddSingleton<MilestoneStore>();

// outbox dispatcher: submissions start the process, supplements continue it (own Keycloak client applications)
builder.Services.AddProcessMessages();
builder.Services.AddSingleton<ProcessDispatcher>();
builder.Services.AddHostedService(services => services.GetRequiredService<ProcessDispatcher>());

// outbox dispatcher to Kafka: the event log as application events (topic application-events) for Notifications
builder.Services.AddSingleton<IApplicationEventPublisher>(services =>
    new KafkaApplicationEventPublisher(services.GetRequiredService<IConfiguration>()[KafkaSetup.BootstrapServersKey] ?? ""));
builder.Services.AddSingleton<EventDispatcher>();
builder.Services.AddHostedService(services => services.GetRequiredService<EventDispatcher>());

// the customer's token on /api/v1/me (Keycloak, client customer-portal, audience applications)
builder.Services.AddCustomerAuthentication(audience: "applications");

builder.Services.Configure<FormOptions>(o => o.MultipartBodyLengthLimit = DocumentSlots.MaxRequestBytes);
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = DocumentSlots.MaxRequestBytes);

builder.Services.AddApiDocs("Applications API",
    "Application file (spis vloge): customer submissions and supplements with their documents, the case file opened by the " +
    "process (step *Ustvari spis vloge*) and the event log of each application.\n\n" +
    "Routes under `/api/v1/me` are the customer's (portal): they need the customer's access token and show only the " +
    "customer's own applications. The other routes are for the process, the agents' tools and tests.\n\n" +
    "Submissions are multipart/form-data with one part per document slot and require an `Idempotency-Key` header: " +
    "the same key with the same content returns the existing application.");
builder.Services.AddProblemDetails();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();

app.MapApiDocs("Applications API");
app.MapHealthEndpoints();
app.MapApplicationEndpoints();
app.MapRecordEndpoints();
app.MapMilestoneEndpoints();
app.MapCustomerEndpoints();

await app.RunAsync();
return 0;
