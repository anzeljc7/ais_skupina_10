using Applications.Api;
using Applications.Api.Data;
using Applications.Api.Domain;
using Applications.Api.Endpoints;
using Applications.Api.Infrastructure;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http.Features;
using Npgsql;

if (args.Contains("--health-check"))
{
    return await HealthProbe.RunAsync();
}

var builder = WebApplication.CreateBuilder(args);

// read lazily, so that configuration set by tests (WebApplicationFactory) applies
builder.Services.AddSingleton(sp => NpgsqlDataSource.Create(
    sp.GetRequiredService<IConfiguration>().GetConnectionString("Applications")
    ?? throw new InvalidOperationException("Connection string 'Applications' is not configured (ConnectionStrings__Applications).")));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ApplicationStore>();
builder.Services.AddSingleton<RecordStore>();
builder.Services.AddSingleton<SchemaMigrator>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<SchemaMigrator>());

builder.Services.Configure<FormOptions>(o => o.MultipartBodyLengthLimit = DocumentSlots.MaxRequestBytes);
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = DocumentSlots.MaxRequestBytes);

builder.Services.AddApiDocs();
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

app.MapApiDocs();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready");
app.MapApplicationEndpoints();
app.MapRecordEndpoints();

await app.RunAsync();
return 0;
