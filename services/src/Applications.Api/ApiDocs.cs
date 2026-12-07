using Scalar.AspNetCore;

namespace Applications.Api;

/// <summary>OpenAPI document (/openapi/v1.json) and its interactive reference (/scalar/v1, also served at /).</summary>
internal static class ApiDocs
{
    private const string Title = "Applications API";

    private const string Description =
        "Application file (spis vloge): customer submissions and supplements with their documents, the case file opened by the " +
        "process (step *Ustvari spis vloge*) and the event log of each application.\n\n" +
        "Submissions are multipart/form-data with one part per document slot and require an `Idempotency-Key` header: " +
        "the same key with the same content returns the existing application.";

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
