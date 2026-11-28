using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Registries.Tests;

/// <summary>
/// The Registries service gives the same results as the Python calculator for every application of the test set.
/// Requests are sent exactly as exported, so the REST contract is checked as well.
/// </summary>
public class ReferenceTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client = factory.CreateClient();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> ClaimsHistories => Reference.CaseIds("claimsHistory");
    public static TheoryData<string> Verifications => Reference.CaseIds("verifications");
    public static TheoryData<string> ValueEstimates => Reference.CaseIds("valueEstimates");

    [Fact]
    public void Reference_covers_the_test_set()
    {
        Assert.Equal((35, 34, 14), (Reference.Section("claimsHistory").Count, Reference.Section("verifications").Count,
            Reference.Section("valueEstimates").Count));
    }

    [Theory]
    [MemberData(nameof(ClaimsHistories))]
    public async Task Claims_history_matches_calculator(string caseId)
    {
        var reference = Reference.Case("claimsHistory", caseId);

        var body = await _client.GetFromJsonAsync<JsonNode>(
            $"/api/v1/customers/{reference["customerId"]}/claims-history?asOf={reference["asOf"]}", Ct);

        Assert.True(JsonNode.DeepEquals(reference["expected"], body), $"expected {reference["expected"]}, got {body}");
    }

    [Theory]
    [MemberData(nameof(Verifications))]
    public async Task Verification_facts_match_calculator(string caseId)
    {
        var reference = Reference.Case("verifications", caseId);

        var response = await _client.PostAsJsonAsync("/api/v1/verifications", reference["request"], Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<JsonNode>(Ct))!.AsObject();
        body.Remove("mismatches"); // evidence for the underwriter; the calculator only produces facts
        Assert.True(JsonNode.DeepEquals(reference["expected"], body), $"expected {reference["expected"]}, got {body}");
    }

    [Theory]
    [MemberData(nameof(ValueEstimates))]
    public async Task Value_estimate_matches_calculator(string caseId)
    {
        var reference = Reference.Case("valueEstimates", caseId);

        var response = await _client.PostAsJsonAsync("/api/v1/value-estimates", reference["request"], Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<JsonNode>(Ct))!;
        Assert.Equal((int)reference["expected"]!["value"]!, (int)body["value"]!);
    }
}

/// <summary>The service owns a copy of the registry data; it must stay identical to test-cases/data.</summary>
public class DataConsistencyTests
{
    [Theory]
    [InlineData("vehicle_register.json")]
    [InlineData("claims_history.json")]
    [InlineData("value_catalog.json")]
    public void Service_data_equals_the_test_case_source(string file)
    {
        var service = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Data", file)));
        var source = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "SourceData", file)));

        Assert.True(JsonNode.DeepEquals(source, service),
            $"services/src/Registries.Api/Data/{file} differs from test-cases/data/{file}; copy it again");
    }
}
