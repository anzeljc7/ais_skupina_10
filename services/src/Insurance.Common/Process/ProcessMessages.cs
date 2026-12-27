using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Insurance.Common.Process;

/// <summary>
/// A message to the process: name and correlation key (the application id) as in the model, a message id that makes a
/// repeated publication a no-op within the time to live, and the variables it sets (e.g. applicationId on a start event).
/// </summary>
public sealed record ProcessMessage(
    string Name,
    string CorrelationKey,
    string MessageId,
    TimeSpan TimeToLive,
    IReadOnlyDictionary<string, object?>? Variables = null);

/// <summary>Messages to the process (Camunda), correlated by the application id.</summary>
public interface IProcessMessages
{
    /// <summary>
    /// Publishes the message; throws <see cref="ProcessUnavailableException"/> when Camunda or Keycloak cannot be reached,
    /// does not answer in time or refuses it.
    /// </summary>
    Task PublishAsync(ProcessMessage message, CancellationToken ct);
}

public sealed class ProcessUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Camunda 8 REST API (POST /v2/messages/publication) with a token of the service's own Keycloak client
/// (client credentials; the client needs the audience camunda, the client_id claim and a Camunda role).
/// Configuration: Camunda:RestUrl, Camunda:TokenUrl, Camunda:ClientId, Camunda:ClientSecret.
/// </summary>
public sealed class CamundaMessages(IHttpClientFactory clients, IConfiguration configuration, TimeProvider clock) : IProcessMessages, IDisposable
{
    public const string HttpClientName = "camunda";

    private readonly SemaphoreSlim _tokenLock = new(1, 1);
    private string? _token;
    private DateTimeOffset _tokenExpires;

    public async Task PublishAsync(ProcessMessage message, CancellationToken ct)
    {
        var (name, correlationKey) = (message.Name, message.CorrelationKey);
        var baseUrl = configuration["Camunda:RestUrl"] ?? "http://camunda:8080";
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl.TrimEnd('/')}/v2/messages/publication")
            {
                Content = JsonContent.Create(new Publication(name, correlationKey, (long)message.TimeToLive.TotalMilliseconds,
                    message.MessageId, message.Variables)),
            };
            request.Headers.Authorization = new("Bearer", await TokenAsync(ct).ConfigureAwait(false));
            using var response = await clients.CreateClient(HttpClientName).SendAsync(request, ct).ConfigureAwait(false);
            // 409: a message with this id was already published (a retry); the process has it
            if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.Conflict)
            {
                throw new ProcessUnavailableException($"Camunda refused message {name} for {correlationKey}: {(int)response.StatusCode}");
            }
        }
        catch (HttpRequestException e)
        {
            throw new ProcessUnavailableException($"Camunda is not reachable for message {name}", e);
        }
        catch (TaskCanceledException e) when (!ct.IsCancellationRequested)
        {
            // the HttpClient timeout (10 s), not the caller
            throw new ProcessUnavailableException($"Camunda or Keycloak did not answer in time for message {name}", e);
        }
        catch (JsonException e)
        {
            throw new ProcessUnavailableException("unreadable token response from Keycloak", e);
        }
    }

    private async Task<string> TokenAsync(CancellationToken ct)
    {
        await _tokenLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_token is not null && clock.GetUtcNow() < _tokenExpires)
            {
                return _token;
            }

            var tokenUrl = configuration["Camunda:TokenUrl"] ?? "http://keycloak:8080/realms/ais10/protocol/openid-connect/token";
            using var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = configuration["Camunda:ClientId"] ?? throw new InvalidOperationException("Camunda:ClientId is not set"),
                ["client_secret"] = configuration["Camunda:ClientSecret"] ?? throw new InvalidOperationException("Camunda:ClientSecret is not set"),
            });
            using var response = await clients.CreateClient(HttpClientName).PostAsync(tokenUrl, form, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new ProcessUnavailableException($"no token for Camunda: {(int)response.StatusCode}");
            }

            var token = await response.Content.ReadFromJsonAsync<TokenResponse>(ct).ConfigureAwait(false)
                        ?? throw new ProcessUnavailableException("empty token response");
            _token = token.AccessToken;
            _tokenExpires = clock.GetUtcNow().AddSeconds(Math.Max(0, token.ExpiresIn - 30));
            return _token;
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    public void Dispose() => _tokenLock.Dispose();

    private sealed record Publication(
        string Name,
        string CorrelationKey,
        long TimeToLive,
        string MessageId,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, object?>? Variables);

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string AccessToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);
}

public static class ProcessMessagesServiceCollectionExtensions
{
    public static IServiceCollection AddProcessMessages(this IServiceCollection services)
    {
        services.AddHttpClient(CamundaMessages.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(10));
        services.AddSingleton<IProcessMessages, CamundaMessages>();
        return services;
    }
}
