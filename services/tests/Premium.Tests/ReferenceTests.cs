using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Premium.Tests;

/// <summary>
/// Goal C4: for the same input the Premium service and the Python calculator give the same premium to the cent.
/// The request JSON is sent exactly as exported, so the REST contract is checked as well.
/// </summary>
public class ReferenceTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client = factory.CreateClient();

    public static TheoryData<string> Premiums => Reference.CaseIds("premiums");

    [Fact]
    public void Reference_contains_all_32_offers_of_the_test_set() => Assert.Equal(32, Reference.Section("premiums").Count);

    [Theory]
    [MemberData(nameof(Premiums))]
    public async Task Premium_matches_calculator_to_the_cent(string caseId)
    {
        var reference = Reference.Case("premiums", caseId);

        var response = await _client.PostAsJsonAsync("/api/v1/premiums/calculate", reference["request"],
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<JsonNode>(TestContext.Current.CancellationToken))!;
        var expected = reference["expected"]!;
        Assert.Equal(
            ((string?)expected["mtpl"], (string?)expected["casco"], (string?)expected["total"], (string?)expected["tariff"]),
            ((string?)body["mtpl"], (string?)body["casco"], (string?)body["total"], (string?)body["tariff"]));
    }
}
