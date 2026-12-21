using System.Net.Http.Json;

namespace Offers.Api.Integration;

/// <summary>Tells Applications that the customer accepted the offer (milestone offer-acceptance).</summary>
public interface IApplicationsMilestones
{
    Task OfferAcceptedAsync(Guid applicationId, string offerNumber, CancellationToken ct);
}

/// <summary>
/// Best effort: the process is already told; if Applications misses the acceptance, the policy milestone still moves the
/// application from PONUDBA to SKLENJENO. Configuration: Applications:Url (default http://applications:8080).
/// </summary>
public sealed partial class ApplicationsMilestones(IHttpClientFactory clients, IConfiguration configuration, ILogger<ApplicationsMilestones> logger)
    : IApplicationsMilestones
{
    public const string HttpClientName = "applications";

    public async Task OfferAcceptedAsync(Guid applicationId, string offerNumber, CancellationToken ct)
    {
        var baseUrl = (configuration["Applications:Url"] ?? "http://applications:8080").TrimEnd('/');
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/v1/applications/{applicationId}/offer-acceptance")
            {
                Content = JsonContent.Create(new { offerNumber }),
            };
            request.Headers.Add("X-Actor", "offers");
            using var response = await clients.CreateClient(HttpClientName).SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                LogRefused(logger, applicationId, offerNumber, (int)response.StatusCode);
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            LogUnreachable(logger, e, applicationId, offerNumber);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Applications refused the acceptance of {OfferNumber} for {ApplicationId}: {Status}")]
    private static partial void LogRefused(ILogger logger, Guid applicationId, string offerNumber, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Applications not reachable for the acceptance of {OfferNumber} for {ApplicationId}")]
    private static partial void LogUnreachable(ILogger logger, Exception exception, Guid applicationId, string offerNumber);
}
