using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Insurance.TestSupport;

/// <summary>
/// Customer tokens like Keycloak's (realm ais10, client customer-portal), signed with a key that only the tests know.
/// The service under test gets this key instead of Keycloak's JWKS, so the tests need no Keycloak.
/// </summary>
public static class TestTokens
{
    public const string Issuer = "http://localhost:8180/realms/ais10";

    private static readonly RsaSecurityKey Key = new(RSA.Create(2048)) { KeyId = "test-key" };

    /// <summary>A key nobody trusts, for forged tokens.</summary>
    private static readonly RsaSecurityKey OtherKey = new(RSA.Create(2048)) { KeyId = "test-key" };

    /// <summary>Makes the service validate tokens with the test key (call in WebApplicationFactory.ConfigureWebHost).</summary>
    public static void UseTestKey(this IServiceCollection services) =>
        services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
        {
            var configuration = new OpenIdConnectConfiguration { Issuer = Issuer };
            configuration.SigningKeys.Add(Key);
            options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
        });

    /// <summary>A customer's token for the service <paramref name="audience"/>.</summary>
    public static string Customer(string sub, string audience, string[]? roles = null, TimeSpan? lifetime = null,
        string issuer = Issuer, bool forged = false, string? customerNumber = null)
    {
        var now = DateTime.UtcNow;
        var expires = now + (lifetime ?? TimeSpan.FromMinutes(5));
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            IssuedAt = expires < now ? expires.AddMinutes(-5) : now,
            NotBefore = expires < now ? expires.AddMinutes(-5) : now,
            Expires = expires,
            SigningCredentials = new SigningCredentials(forged ? OtherKey : Key, SecurityAlgorithms.RsaSha256),
            Subject = new ClaimsIdentity([new Claim("sub", sub), new Claim("azp", "customer-portal"),
                new Claim("preferred_username", "test-" + sub[..Math.Min(8, sub.Length)])]),
            Claims = new Dictionary<string, object>
            {
                ["realm_access"] = new Dictionary<string, object> { ["roles"] = roles ?? ["default-roles-ais10", "stranka"] },
            },
        };
        if (customerNumber is not null)
        {
            descriptor.Claims["customer_number"] = customerNumber;
        }

        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    /// <summary>A new customer id (Keycloak subjects are UUIDs).</summary>
    public static string NewCustomer() => Guid.NewGuid().ToString();
}
