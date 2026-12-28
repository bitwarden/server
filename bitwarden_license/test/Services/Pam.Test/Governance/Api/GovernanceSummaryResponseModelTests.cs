using System.Text.Json;
using System.Text.Json.Nodes;
using Bit.Services.Pam.Governance.Api.Models.Response;
using Bit.Services.Pam.Governance.Models;
using Xunit;

namespace Bit.Services.Pam.Test.Governance.Api;

/// <summary>Pins the summary's wire shape: the web client reads exactly these fields.</summary>
public class GovernanceSummaryResponseModelTests
{
    private static readonly JsonSerializerOptions _webOptions = new(JsonSerializerDefaults.Web);

    private static JsonObject Serialize(GovernanceCoverage coverage) =>
        JsonSerializer.SerializeToNode(new GovernanceSummaryResponseModel(coverage), _webOptions)!.AsObject();

    private static void AssertCounts(JsonNode? node, params (string Name, int Value)[] expected)
    {
        var counts = Assert.IsType<JsonObject>(node);
        Assert.Equal(expected.Select(e => e.Name), counts.Select(p => p.Key));
        Assert.All(expected, e => Assert.Equal(e.Value, counts[e.Name]!.GetValue<int>()));
    }

    [Fact]
    public void Serialize_CarriesOnlyTheObjectAndTheThreeCountGroups()
    {
        var json = Serialize(new GovernanceCoverage(3, 1, 9, 4, 2, 2));

        Assert.Equal(["object", "collections", "items", "rules"], json.Select(p => p.Key));
        Assert.Equal("governanceSummary", json["object"]!.GetValue<string>());
        AssertCounts(json["collections"], ("total", 3), ("gated", 1), ("ungated", 2));
        AssertCounts(json["items"], ("total", 9), ("gated", 4), ("ungated", 5), ("gapped", 2));
        AssertCounts(json["rules"], ("enabled", 2));
    }

    [Fact]
    public void Constructor_RejectsANullCoverage()
    {
        Assert.Throws<ArgumentNullException>(() => new GovernanceSummaryResponseModel(null!));
    }
}
