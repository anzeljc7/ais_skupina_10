using System.Net;
using System.Text;
using Insurance.Common;
using Insurance.Common.Process;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Offers.Api.Contracts;
using Offers.Api.Domain;

namespace Offers.Tests;

public sealed class OfferComposerTests
{
    private static readonly OfferComposer.Premium V04 = new(225.50m, 632.40m, 857.90m,
        new PremiumBreakdown(410, 5, 0.55m, false, 1, new CascoBreakdown(18600, 3, 0.034m, 1, 1.00m)), "tarifa-v1");

    [Theory]
    [InlineData("Premija znaša 225,50 EUR.", new[] { "225.50" })]
    [InlineData("Vrednost vozila 18.600 EUR, skupaj 857,90 €", new[] { "18600", "857.90" })]
    [InlineData("Skupaj 1.044,90 in 412.50", new[] { "1044.90", "412.50" })]
    [InlineData("razred 5, 110 kW, 3 leta, franšiza 1 %, 18.600 brez valute", new string[0])]
    [InlineData("faktor razreda 0,55", new[] { "0.55" })]
    [InlineData("Skupna premija znaša 950 evrov, kasko 412,5 EUR", new[] { "950", "412.5" })]
    [InlineData("premija 225,50 eur oziroma € 857,90 ali EUR 18.600", new[] { "225.50", "857.90", "18600" })]
    [InlineData("vrednost 18.600 evra in 1.044,9 €", new[] { "18600", "1044.9" })]
    public void Amounts_are_numbers_with_a_currency_or_two_decimals(string text, string[] expected) =>
        Assert.Equal(expected.Select(e => decimal.Parse(e, System.Globalization.CultureInfo.InvariantCulture)), OfferComposer.Amounts(text));

    [Theory]
    [InlineData("AO 225,50 EUR, kasko 632,40 EUR za vozilo vredno 18.600 EUR, skupaj 857,90 EUR.", "agent")]
    [InlineData("Razred 5 s faktorjem 0,55 in osnovo 410 EUR.", "agent")]
    [InlineData("Brez zneskov: upoštevali smo razred 5 in starost vozila.", "agent")]
    [InlineData("Premija AO je 230,00 EUR.", "predloga")]
    [InlineData("Vozilo je vredno 19.000 EUR.", "predloga")]
    [InlineData("Skupna premija znaša 950 evrov.", "predloga")]
    [InlineData("Kasko znaša 632,5 EUR.", "predloga")]
    [InlineData("Kasko znaša 632,4 EUR, skupaj 857,90 evra.", "agent")]
    [InlineData("   ", "predloga")]
    public void Only_amounts_of_the_premium_record_keep_the_agents_text(string text, string source) =>
        Assert.Equal(source, OfferComposer.Justification(text, V04).Source);

    [Fact]
    public void A_young_driver_and_the_starting_class_are_named()
    {
        var premium = V04 with { Breakdown = V04.Breakdown with { PremiumClass = 14, YoungDriver = true, YoungDriverFactor = 1.3m, Casco = null } };

        var considered = OfferComposer.Considered(premium, vehicle: null);

        Assert.Equal(["začetni premijski razred 14", "mladi voznik (mlajši od 24 let ali izpit manj kot 3 leta)"], considered);
        Assert.Contains("začetni premijski razred ter doplačilo za mladega voznika.", OfferComposer.Template(premium), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1044.9, "1.044,90 EUR")]
    [InlineData(0, "0,00 EUR")]
    [InlineData(1234567.5, "1.234.567,50 EUR")]
    public void Money_is_written_the_slovenian_way(decimal amount, string expected) => Assert.Equal(expected, SlovenianFormat.Money(amount));

    [Theory]
    [InlineData(1, "1 leto")]
    [InlineData(2, "2 leti")]
    [InlineData(4, "4 leta")]
    [InlineData(11, "11 let")]
    [InlineData(102, "102 leti")]
    public void Years_follow_the_slovenian_dual_and_plural(int n, string expected) => Assert.Equal(expected, SlovenianFormat.Years(n));
}

public sealed class CamundaMessagesTests
{
    private const string Token = """{"access_token":"t1","expires_in":300}""";

    private sealed class Camunda(Func<HttpRequestMessage, HttpStatusCode> publication, string token = Token, TimeSpan? delay = null)
        : HttpMessageHandler
    {
        public List<string> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Calls.Add($"{request.RequestUri!.AbsolutePath} {request.Headers.Authorization} {body}");
            if (request.RequestUri.AbsolutePath.EndsWith("/token", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(token, Encoding.UTF8, "application/json") };
            }

            if (delay is { } wait)
            {
                await Task.Delay(wait, cancellationToken);
            }

            return new HttpResponseMessage(publication(request));
        }
    }

    private static (CamundaMessages Messages, Camunda Handler) Create(Func<HttpRequestMessage, HttpStatusCode> publication,
        string token = Token, TimeSpan? delay = null, TimeSpan? timeout = null)
    {
        var handler = new Camunda(publication, token, delay);
        var services = new ServiceCollection();
        services.AddHttpClient(CamundaMessages.HttpClientName, client => client.Timeout = timeout ?? TimeSpan.FromSeconds(10))
            .ConfigurePrimaryHttpMessageHandler(() => handler);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Camunda:RestUrl"] = "http://camunda:8080",
            ["Camunda:TokenUrl"] = "http://keycloak:8080/realms/ais10/protocol/openid-connect/token",
            ["Camunda:ClientId"] = "offers",
            ["Camunda:ClientSecret"] = "s",
        }).Build();
        var provider = services.BuildServiceProvider();
        return (new CamundaMessages(provider.GetRequiredService<IHttpClientFactory>(), configuration, TimeProvider.System), handler);
    }

    [Fact]
    public async Task A_message_is_published_with_a_cached_token()
    {
        var (messages, camunda) = Create(_ => HttpStatusCode.OK);

        await messages.PublishAsync(new("offer-accepted", "app-1", "offer-accepted:PON-2026-0001", TimeSpan.FromHours(1)), CancellationToken.None);
        await messages.PublishAsync(new("application-received", "app-2", "application-received:app-2", TimeSpan.Zero,
            new Dictionary<string, object?> { ["applicationId"] = "app-2" }), CancellationToken.None);

        Assert.Single(camunda.Calls, c => c.StartsWith("/realms/ais10/protocol/openid-connect/token", StringComparison.Ordinal));
        var publication = camunda.Calls.First(c => c.StartsWith("/v2/messages/publication", StringComparison.Ordinal));
        Assert.Contains("Bearer t1", publication, StringComparison.Ordinal);
        Assert.Contains("\"name\":\"offer-accepted\"", publication, StringComparison.Ordinal);
        Assert.Contains("\"correlationKey\":\"app-1\"", publication, StringComparison.Ordinal);
        Assert.Contains("\"timeToLive\":3600000", publication, StringComparison.Ordinal);
        Assert.Contains("\"messageId\":\"offer-accepted:PON-2026-0001\"", publication, StringComparison.Ordinal);
        Assert.DoesNotContain("variables", publication, StringComparison.Ordinal);
        var start = camunda.Calls.Last(c => c.StartsWith("/v2/messages/publication", StringComparison.Ordinal));
        Assert.Contains("\"timeToLive\":0", start, StringComparison.Ordinal);
        Assert.Contains("\"variables\":{\"applicationId\":\"app-2\"}", start, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_already_published_message_is_fine_and_a_refusal_is_unavailable()
    {
        var (duplicate, _) = Create(_ => HttpStatusCode.Conflict);
        var (failing, _) = Create(_ => HttpStatusCode.InternalServerError);

        await duplicate.PublishAsync(new("offer-accepted", "app-1", "m-1", TimeSpan.FromHours(1)), CancellationToken.None);
        await Assert.ThrowsAsync<ProcessUnavailableException>(() =>
            failing.PublishAsync(new("offer-accepted", "app-1", "m-1", TimeSpan.FromHours(1)), CancellationToken.None));
    }

    [Fact]
    public async Task A_slow_camunda_or_a_bad_token_response_is_unavailable()
    {
        var (slow, _) = Create(_ => HttpStatusCode.OK, delay: TimeSpan.FromSeconds(5), timeout: TimeSpan.FromMilliseconds(200));
        var (badToken, _) = Create(_ => HttpStatusCode.OK, token: "<html>proxy error</html>");

        await Assert.ThrowsAsync<ProcessUnavailableException>(() =>
            slow.PublishAsync(new("offer-accepted", "app-1", "m-1", TimeSpan.FromHours(1)), CancellationToken.None));
        await Assert.ThrowsAsync<ProcessUnavailableException>(() =>
            badToken.PublishAsync(new("offer-accepted", "app-1", "m-1", TimeSpan.FromHours(1)), CancellationToken.None));
    }

    [Fact]
    public async Task A_cancelled_caller_is_not_unavailable()
    {
        var (slow, _) = Create(_ => HttpStatusCode.OK, delay: TimeSpan.FromSeconds(5));
        using var cancelled = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            slow.PublishAsync(new("offer-accepted", "app-1", "m-1", TimeSpan.FromHours(1)), cancelled.Token));
    }
}
