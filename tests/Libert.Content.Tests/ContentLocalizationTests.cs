using Libert.Content;
using Libert.Core.Identity;
using Xunit;

namespace Libert.Content.Tests;

public sealed class ContentLocalizationTests
{
    private const string Document = """
        {
          "version": 1,
          "date": "2026-12-30",
          "contents": [
            {
              "id": "prehistoire.item.wood",
              "category": "item",
              "parameters": { "label": { "value": "bois legacy" } },
              "metadata": {
                "version": 1,
                "status": "draft",
                "provenance": { "kind": "fiction", "source": "Test" },
                "labels": { "fr": "Bois", "en": "Wood", "en-US": "Timber" }
              }
            },
            {
              "id": "prehistoire.item.stone",
              "category": "item",
              "parameters": { "label": { "value": "la pierre" } }
            }
          ]
        }
        """;

    [Fact]
    public void Label_PrefersExactLocaleThenNeutralLanguage()
    {
        var catalog = ContentCatalog.Load(Document);
        Assert.True(catalog.IsSuccess, catalog.Error?.Message);
        var entry = catalog.Value.Get(ContentId.Parse("prehistoire.item.wood")).Value;

        Assert.Equal("Timber", ContentLocalization.Label(entry, "en-US"));
        Assert.Equal("Wood", ContentLocalization.Label(entry, "en-GB"));
        Assert.Equal("Bois", ContentLocalization.Label(entry, "fr-CA"));
    }

    [Fact]
    public void Label_FallsBackToFrenchThenLegacyParameter()
    {
        var catalog = ContentCatalog.Load(Document);
        Assert.True(catalog.IsSuccess, catalog.Error?.Message);
        var localized = catalog.Value.Get(ContentId.Parse("prehistoire.item.wood")).Value;
        var legacy = catalog.Value.Get(ContentId.Parse("prehistoire.item.stone")).Value;

        Assert.Equal("Bois", ContentLocalization.Label(localized, "de-DE"));
        Assert.Equal("la pierre", ContentLocalization.Label(legacy, "en-US"));
    }

    [Fact]
    public void Name_UsesLocalizedLabelAndKeepsStableId()
    {
        var catalog = ContentCatalog.Load(Document);
        Assert.True(catalog.IsSuccess, catalog.Error?.Message);
        var entry = catalog.Value.Get(ContentId.Parse("prehistoire.item.wood")).Value;

        Assert.Equal("Timber", ContentLocalization.Name(entry, "en-US"));
        Assert.Equal("prehistoire.item.wood", entry.Id.ToString());
    }
}
