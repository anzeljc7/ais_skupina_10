using Scalar.AspNetCore;

namespace Premium.Api;

/// <summary>OpenAPI document (/openapi/v1.json) and its interactive reference (/scalar/v1, also served at /).</summary>
internal static class ApiDocs
{
    private const string Title = "Premium API";

    private const string Description =
        "Annual MTPL (AO) and casco premium by tariff `tarifa-v1`. Process step: *Izračunaj premijo*.\n\n" +
        "Amounts are strings with two decimals. Young driver and vehicle age are derived from the dates.";

    public static IServiceCollection AddApiDocs(this IServiceCollection services) =>
        services.AddOpenApi(options => options.AddDocumentTransformer((document, _, _) =>
        {
            document.Info.Title = Title;
            document.Info.Description = Description;
            return Task.CompletedTask;
        }));

    public static WebApplication MapApiDocs(this WebApplication app)
    {
        app.MapOpenApi();
        app.MapScalarApiReference(options => options
            .WithTitle(Title)
            .WithDefaultHttpClient(ScalarTarget.Shell, ScalarClient.Curl));
        app.MapGet("/", () => Results.Redirect("/scalar/v1")).ExcludeFromDescription();
        return app;
    }
}
