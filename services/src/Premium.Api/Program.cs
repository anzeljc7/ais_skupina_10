using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Premium.Api;
using Premium.Api.Endpoints;

if (args.Contains("--health-check"))
{
    return await HealthProbe.RunAsync();
}

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

app.MapOpenApi();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready");
app.MapPremiumEndpoints();

await app.RunAsync();
return 0;
