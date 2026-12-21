using System.Net;
using System.Net.Http.Json;
using Policies.Api.Contracts;

namespace Policies.Api.Integration;

public sealed class OffersUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Reads an offer from Offers; the policy is issued only for an accepted one.</summary>
public interface IOffersClient
{
    /// <summary>The offer, or null if Offers does not know the number; throws <see cref="OffersUnavailableException"/>.</summary>
    Task<AcceptedOffer?> GetAsync(string number, CancellationToken ct);
}

/// <summary>Offers REST API; configuration Offers:Url (default http://offers:8080).</summary>
public sealed class OffersClient(IHttpClientFactory clients, IConfiguration configuration) : IOffersClient
{
    public const string HttpClientName = "offers";

    public async Task<AcceptedOffer?> GetAsync(string number, CancellationToken ct)
    {
        var baseUrl = (configuration["Offers:Url"] ?? "http://offers:8080").TrimEnd('/');
        try
        {
            using var response = await clients.CreateClient(HttpClientName)
                .GetAsync($"{baseUrl}/api/v1/offers/{Uri.EscapeDataString(number)}", ct).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new OffersUnavailableException($"Offers answered {(int)response.StatusCode} for {number}");
            }

            return await response.Content.ReadFromJsonAsync<AcceptedOffer>(ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new OffersUnavailableException("Offers is not reachable", e);
        }
    }
}
