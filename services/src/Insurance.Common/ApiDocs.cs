using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;
using Scalar.AspNetCore;

namespace Insurance.Common;

/// <summary>OpenAPI document (/openapi/v1.json) and its interactive reference (/scalar/v1, also served at /).</summary>
public static class ApiDocs
{
    public static IServiceCollection AddApiDocs(this IServiceCollection services, string title, string description) =>
        services.AddOpenApi(options =>
        {
            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Info.Title = title;
                document.Info.Description = description;
                return Task.CompletedTask;
            });
            options.AddDocumentTransformer<BearerSecurityScheme>();
        });

    public static WebApplication MapApiDocs(this WebApplication app, string title)
    {
        app.MapOpenApi();
        app.MapScalarApiReference(options => options
            .WithTitle(title)
            .WithDefaultHttpClient(ScalarTarget.Shell, ScalarClient.Curl));
        app.MapGet("/", () => Results.Redirect("/scalar/v1")).ExcludeFromDescription();
        return app;
    }

    /// <summary>Documents the customer token (Keycloak, client customer-portal) used by the /api/v1/me routes.</summary>
    private sealed class BearerSecurityScheme : IOpenApiDocumentTransformer
    {
        public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
        {
            document.Components ??= new OpenApiComponents();
            document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
            document.Components.SecuritySchemes["customer"] = new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                Description = "Access token of a customer (Keycloak realm ais10, client customer-portal, realm role stranka). " +
                              "Only the /api/v1/me routes need it.",
            };
            return Task.CompletedTask;
        }
    }
}
