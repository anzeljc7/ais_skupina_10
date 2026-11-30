using Scalar.AspNetCore;

namespace Registries.Api;

/// <summary>OpenAPI document (/openapi/v1.json) and its interactive reference (/scalar/v1, also served at /).</summary>
internal static class ApiDocs
{
    private const string Title = "Registries API";

    private const string Description =
        "Simulated insurer registries (vehicle register, claims history, value catalog) and data verification. " +
        "Process step: *Preveri podatke, zaznaj neskladja*.\n\n" +
        "Verification returns facts and mismatches with evidence; flags and route are decided by the DMN tables.";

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
