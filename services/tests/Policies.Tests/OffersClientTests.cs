using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Policies.Api.Integration;

namespace Policies.Tests;

public sealed class OffersClientTests
{
    private sealed class Offers(HttpStatusCode status, string body = "") : HttpMessageHandler
    {
        public Uri? Requested { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requested = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private static (OffersClient Client, Offers Handler) Create(HttpStatusCode status, string body = "")
    {
        var handler = new Offers(status, body);
        var services = new ServiceCollection();
        services.AddHttpClient(OffersClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => handler);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Offers:Url"] = "http://offers:8080/" }).Build();
        return (new OffersClient(services.BuildServiceProvider().GetRequiredService<IHttpClientFactory>(), configuration), handler);
    }

    [Fact]
    public async Task An_offer_is_read_by_number()
    {
        var (client, offers) = Create(HttpStatusCode.OK, """
            {"number":"PON-2026-0001","applicationId":"0193b0c2-6f1e-7a10-9a41-2b7c1e0f4a01","owner":"s1","status":"SPREJETA",
             "insuranceType":"AO","deductible":null,"mtpl":"154.00","casco":"0.00","total":"154.00","tariff":"tarifa-v1",
             "validUntil":"2027-01-20","considered":[],"justification":"x","customer":{"name":"Ana"}}
            """);

        var offer = await client.GetAsync("PON-2026-0001", CancellationToken.None);

        Assert.Equal("http://offers:8080/api/v1/offers/PON-2026-0001", offers.Requested?.ToString());
        Assert.Equal(("SPREJETA", "154.00", "Ana"), (offer!.Status, offer.Total, offer.Customer?.Name));
    }

    [Fact]
    public async Task An_unknown_offer_is_null_and_an_error_is_unavailable()
    {
        var (unknown, _) = Create(HttpStatusCode.NotFound);
        var (failing, _) = Create(HttpStatusCode.InternalServerError);

        Assert.Null(await unknown.GetAsync("PON-2026-0000", CancellationToken.None));
        await Assert.ThrowsAsync<OffersUnavailableException>(() => failing.GetAsync("PON-2026-0000", CancellationToken.None));
    }
}
