using System.Text.Json.Nodes;

namespace Premium.Tests;

/// <summary>Reference cases exported from the Python calculator (test-cases/data/service_reference.json).</summary>
internal static class Reference
{
    private static readonly Lazy<JsonNode> Root = new(() => JsonNode.Parse(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Reference", "service_reference.json")))!);

    public static JsonArray Section(string name) => Root.Value[name]!.AsArray();

    public static JsonNode Case(string section, string caseId) =>
        Section(section).First(n => (string?)n!["case"] == caseId)!;

    public static TheoryData<string> CaseIds(string section)
    {
        var data = new TheoryData<string>();
        foreach (var node in Section(section))
        {
            data.Add((string)node!["case"]!);
        }

        return data;
    }
}
