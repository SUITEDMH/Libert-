using Libert.Core.Identity;

namespace Libert.Content.Tests;

public sealed class MarketContentRulesTests
{
    private const string Era = "test.era.base";

    private const string MarketParameters = """
        "barter_reference": { "value": "test.item.fruit" },
        "barter_base.test.item.fruit": { "value": 1 },
        "barter_base.test.item.meat": { "value": 2 },
        "demand_base": { "value": 10 },
        "demand_min": { "value": 1 },
        "demand_max": { "value": 100 },
        "demand_factor_min": { "value": 0.5 },
        "demand_factor_max": { "value": 2.0 },
        "price_factor_min": { "value": 0.25 },
        "price_factor_max": { "value": 4.0 },
        "season_factor.summer.test.item.fruit": { "value": 0.8 },
        "event_factor.test.event.drought.test.item.meat": { "value": 1.5 }
        """;

    [Fact]
    public void FromEra_ReadsRatiosAndDottedEventIdentifiers()
    {
        var catalog = Load(MarketParameters);
        var result = MarketContentRules.FromEra(catalog, ContentId.Parse(Era));

        Assert.True(result.IsSuccess, result.Error?.Message);
        var rules = result.Value!;
        Assert.NotNull(rules);
        Assert.Equal(ContentId.Parse("test.item.fruit"), rules.ReferenceResource);
        Assert.Equal(2, rules.Resources.Count);
        Assert.Equal(0.8m, rules.Resources[ContentId.Parse("test.item.fruit")]
            .SeasonFactors["summer"]);
        Assert.Equal(1.5m, rules.Resources[ContentId.Parse("test.item.meat")]
            .EventFactors["test.event.drought"]);
        Assert.True(ContentSemanticValidator.Validate(catalog).IsSuccess);
    }

    [Fact]
    public void LegacyEraWithoutMarketParameters_RemainsValid()
    {
        var catalog = Load(null);
        var result = MarketContentRules.FromEra(catalog, ContentId.Parse(Era));

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Null(result.Value);
        Assert.True(ContentSemanticValidator.Validate(catalog).IsSuccess);
    }

    [Fact]
    public void PartialMarketBlock_IsRefused()
    {
        var catalog = Load("\"demand_base\": { \"value\": 10 }");

        var result = MarketContentRules.FromEra(catalog, ContentId.Parse(Era));

        Assert.True(result.IsFailure);
        Assert.Equal("content.missing_parameter", result.Error?.Code);
    }

    [Fact]
    public void UnknownMarketItem_IsRefused()
    {
        var catalog = Load(MarketParameters.Replace(
            "barter_base.test.item.meat", "barter_base.test.item.unknown"));

        var result = MarketContentRules.FromEra(catalog, ContentId.Parse(Era));

        Assert.True(result.IsFailure);
        Assert.Equal("content.missing_reference", result.Error?.Code);
    }

    [Fact]
    public void ShippedEras_HaveValidMarketRules()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null
            && !File.Exists(Path.Combine(directory.FullName, "Libert.sln")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        foreach (var name in new[] { "prehistoire", "neolithique" })
        {
            var path = Path.Combine(directory!.FullName, "godot", "content", name + ".json");
            var catalog = ContentCatalog.Load(File.ReadAllText(path));
            Assert.True(catalog.IsSuccess, catalog.Error?.Message);
            var semantic = ContentSemanticValidator.Validate(catalog.Value);
            Assert.True(semantic.IsSuccess, $"{name}: {semantic.Error?.Message}");
            var eraId = ContentId.Parse(name + ".era.base");
            var rules = MarketContentRules.FromEra(catalog.Value, eraId);
            Assert.True(rules.IsSuccess, rules.Error?.Message);
            Assert.NotNull(rules.Value);
            Assert.Equal(4, rules.Value!.Resources.Count);
        }
    }

    private static ContentCatalog Load(string? marketParameters)
    {
        var parameters = marketParameters ?? string.Empty;
        var json = $$"""
            {
              "version": 1,
              "date": "2026-12-30",
              "contents": [
                {
                  "id": "test.era.base",
                  "category": "era",
                  "parameters": { {{parameters}} }
                },
                {
                  "id": "test.item.fruit",
                  "category": "item",
                  "era": "test.era.base"
                },
                {
                  "id": "test.item.meat",
                  "category": "item",
                  "era": "test.era.base"
                },
                {
                  "id": "test.event.drought",
                  "category": "event",
                  "era": "test.era.base"
                }
              ]
            }
            """;
        var result = ContentCatalog.Load(json);
        Assert.True(result.IsSuccess, result.Error?.Message);
        return result.Value;
    }
}
