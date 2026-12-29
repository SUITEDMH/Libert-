using Libert.Core.Identity;

namespace Libert.Content.Tests;

public sealed class ContentEraCatalogTests
{
    [Fact]
    public void Select_WithoutArgumentChoosesThePrehistoricDocument()
    {
        var selected = ContentEraCatalog.Select(null);

        Assert.True(selected.IsSuccess, selected.Error?.Message);
        Assert.Equal("prehistoire", selected.Value.Name);
        Assert.Equal("content/prehistoire.json", selected.Value.DocumentPath);
        Assert.Equal(ContentId.Parse("prehistoire.era.base"), selected.Value.EraId);
    }

    [Fact]
    public void Select_NeolithicChoosesItsOwnDocumentAndEra()
    {
        var selected = ContentEraCatalog.Select("neolithique");

        Assert.True(selected.IsSuccess, selected.Error?.Message);
        Assert.Equal("neolithique", selected.Value.Name);
        Assert.Equal("content/neolithique.json", selected.Value.DocumentPath);
        Assert.Equal(ContentId.Parse("neolithique.era.base"), selected.Value.EraId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("inconnue")]
    [InlineData("../prehistoire")]
    [InlineData("prehistoire/extra")]
    public void Select_UnknownOrUnsafeName_IsRefused(string name)
    {
        var selected = ContentEraCatalog.Select(name);

        Assert.True(selected.IsFailure);
        Assert.Equal("content.unknown_era", selected.Error?.Code);
        Assert.Contains(name, selected.Error?.Message);
    }

    [Fact]
    public void NeolithicEntries_HaveFrenchEditorNames()
    {
        Assert.Equal("Époque néolithique",
            ContentVocabulary.EntryName("neolithique.era.base"));
        Assert.Equal("Tenue d'origine",
            ContentVocabulary.EntryName("neolithique.appearance.outfit"));
        Assert.Equal("Météo",
            ContentVocabulary.EntryName("neolithique.simulation.weather"));
    }

    [Fact]
    public void AvailableDocuments_AreUniqueAndDeterministic()
    {
        var available = ContentEraCatalog.Available;

        Assert.Equal(["prehistoire", "neolithique"], available.Select(era => era.Name));
        Assert.Equal(available.Length, available.Select(era => era.DocumentPath).Distinct().Count());
        Assert.Equal(available.Length, available.Select(era => era.EraId).Distinct().Count());
    }
}
