using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Registries.Api;
using Registries.Api.Data;
using Registries.Api.Endpoints;
using Registries.Api.Infrastructure;
using Registries.Api.Verification;

if (args.Contains("--health-check"))
{
    return await HealthProbe.RunAsync();
}

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<RegistryDataOptions>(builder.Configuration.GetSection(RegistryDataOptions.Section));
builder.Services.Configure<SimulationOptions>(builder.Configuration.GetSection(SimulationOptions.Section));
builder.Services.AddSingleton<IRegistryRepository, JsonRegistryRepository>();
builder.Services.AddSingleton<FailureSimulator>();
builder.Services.AddSingleton<VerificationService>();

builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks().AddCheck<RegistryHealthCheck>("registries");

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

app.MapOpenApi();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready");
app.MapRegistryEndpoints();

await app.RunAsync();
return 0;
