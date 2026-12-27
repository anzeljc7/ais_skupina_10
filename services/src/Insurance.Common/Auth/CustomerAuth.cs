using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Insurance.Common.Auth;

/// <summary>
/// The customer's access token on the /api/v1/me routes: issued by Keycloak (realm ais10) to the customer portal,
/// signed with the realm key, addressed to this service (audience), with the realm role stranka. The customer is the
/// token's subject (sub); it owns the applications it submitted.
/// </summary>
public static class CustomerAuth
{
    public const string Policy = "customer";
    public const string Role = "stranka";

    /// <summary>
    /// The customer's number at the insurer (S-1001), assigned by the insurer as an attribute of the Keycloak user, which the
    /// customer cannot change. A customer who registered in the portal does not have one yet.
    /// </summary>
    public const string CustomerNumberClaim = "customer_number";

    public const string DefaultIssuer = "http://localhost:8180/realms/ais10";

    /// <summary>
    /// Configuration: Auth:Issuer (the public URL in the tokens) and Auth:JwksUrl (where this service reads the keys;
    /// in containers http://keycloak:8080/..., because localhost:8180 is the host's port). A browser cannot set headers
    /// on a WebSocket, so under hubPath (SignalR) the token may also come in the query parameter access_token.
    /// </summary>
    public static IServiceCollection AddCustomerAuthentication(this IServiceCollection services, string audience, string? hubPath = null)
    {
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme).Configure<IConfiguration>((options, configuration) =>
        {
            var issuer = configuration["Auth:Issuer"] ?? DefaultIssuer;
            var jwks = configuration["Auth:JwksUrl"] ?? issuer + "/protocol/openid-connect/certs";
            options.MapInboundClaims = false;
            options.RequireHttpsMetadata = false;
            options.ConfigurationManager = new ConfigurationManager<OpenIdConnectConfiguration>(jwks, new JwksRetriever(issuer),
                new HttpDocumentRetriever { RequireHttps = false });
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidIssuer = issuer,
                ValidAudience = audience,
                NameClaimType = "preferred_username",
                ClockSkew = TimeSpan.FromSeconds(30),
            };
            if (hubPath is not null)
            {
                options.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        if (context.Request.Path.StartsWithSegments(hubPath) && context.Request.Query["access_token"] is [{ Length: > 0 } token])
                        {
                            context.Token = token;
                        }

                        return Task.CompletedTask;
                    },
                };
            }
        });
        services.AddAuthorizationBuilder().AddPolicy(Policy, policy => policy
            .RequireAuthenticatedUser()
            .RequireClaim("sub")
            .RequireAssertion(context => HasRealmRole(context.User, Role)));
        return services;
    }

    /// <summary>The customer: subject of the token. Only call behind the customer policy.</summary>
    public static string CustomerId(this ClaimsPrincipal user) =>
        user.FindFirstValue("sub") ?? throw new InvalidOperationException("no subject in the customer token");

    /// <summary>The customer's number at the insurer; null for a new customer. Only call behind the customer policy.</summary>
    public static string? CustomerNumber(this ClaimsPrincipal user) =>
        user.FindFirstValue(CustomerNumberClaim)?.Trim() is { Length: > 0 } number ? number : null;

    /// <summary>Keycloak puts realm roles in the JSON claim realm_access: {"roles": [...]}.</summary>
    public static bool HasRealmRole(ClaimsPrincipal user, string role)
    {
        foreach (var claim in user.FindAll("realm_access"))
        {
            try
            {
                using var json = JsonDocument.Parse(claim.Value);
                if (json.RootElement.TryGetProperty("roles", out var roles) && roles.ValueKind == JsonValueKind.Array
                    && roles.EnumerateArray().Any(r => r.ValueKind == JsonValueKind.String && r.GetString() == role))
                {
                    return true;
                }
            }
            catch (JsonException)
            {
                // a malformed claim grants nothing
            }
        }

        return false;
    }

    /// <summary>Reads only the key set (JWKS); the issuer is configured, because Keycloak's discovery uses the public URL.</summary>
    private sealed class JwksRetriever(string issuer) : IConfigurationRetriever<OpenIdConnectConfiguration>
    {
        public async Task<OpenIdConnectConfiguration> GetConfigurationAsync(string address, IDocumentRetriever retriever, CancellationToken cancel)
        {
            var json = await retriever.GetDocumentAsync(address, cancel).ConfigureAwait(false);
            var configuration = new OpenIdConnectConfiguration { Issuer = issuer, JwksUri = address };
            foreach (var key in new JsonWebKeySet(json).GetSigningKeys())
            {
                configuration.SigningKeys.Add(key);
            }

            return configuration;
        }
    }
}
