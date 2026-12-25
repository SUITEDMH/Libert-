using Libert.Content;
using Xunit;

namespace Libert.Content.Tests;

/// <summary>
/// Creating an entry from a name. What matters: the identifier is built, not
/// typed; it never collides; and the entry that comes out passes the catalog, so
/// nobody is met with a refusal the moment they press Creer.
/// </summary>
public sealed class ContentEntryDefaultsTests
{
    private static string RepoDocument()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName,
                "godot/content/prehistoire.json");
            if (File.Exists(candidate))
                return File.ReadAllText(candidate);
            directory = directory.Parent!;
        }

        throw new InvalidOperationException("Document du depot introuvable.");
    }

    private static string[] ShippedIds()
    {
        var document = ContentEditor.Load(RepoDocument());
        Assert.True(document.IsSuccess);
        return document.Value.Serialize()
            .Split("\"id\": \"")
            .Skip(1)
            .Select(part => part[..part.IndexOf('"')])
            .ToArray();
    }

    [Theory]
    [InlineData("Bois", "item", "prehistoire.item.bois")]
    [InlineData("Épée en silex", "item", "prehistoire.item.epee_en_silex")]
    [InlineData("Corde", "appearance", "prehistoire.appearance.corde")]
    [InlineData("  Peau  de  bête ", "item", "prehistoire.item.peau_de_bete")]
    public void SuggestId_BuildsTheIdentifierFromTheName(
        string name, string category, string expected)
    {
        var ids = ShippedIds();
        Assert.Equal(expected, ContentEntryDefaults.SuggestId(name, category, ids));
    }

    [Fact]
    public void SuggestId_NeverCollidesWithAnExistingEntry()
    {
        var ids = ShippedIds().ToList();
        var first = ContentEntryDefaults.SuggestId("Bois", "item", ids);
        Assert.Equal("prehistoire.item.bois", first);

        ids.Add(first);
        Assert.Equal("prehistoire.item.bois_2",
            ContentEntryDefaults.SuggestId("Bois", "item", ids));

        ids.Add("prehistoire.item.bois_2");
        Assert.Equal("prehistoire.item.bois_3",
            ContentEntryDefaults.SuggestId("Bois", "item", ids));
    }

    [Fact]
    public void SuggestId_WithoutADocumentPrefix_StartsAtTheCategory()
        => Assert.Equal("item.bois",
            ContentEntryDefaults.SuggestId("Bois", "item", ["item.stone"]));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("!!!")]
    [InlineData(null)]
    public void SuggestId_GivesUpOnANameWithNothingInIt(string? name)
    {
        Assert.Equal(string.Empty,
            ContentEntryDefaults.SuggestId(name, "item", ShippedIds()));
    }

    [Fact]
    public void SuggestId_SurvivesACategoryWithNothingElse()
        => Assert.Equal(string.Empty,
            ContentEntryDefaults.SuggestId("Bois", " ", ShippedIds()));

    [Fact]
    public void Parameters_GiveAnItemItsNameAndAGreyColour()
    {
        var parameters = ContentEntryDefaults.Parameters("item", "Bois");

        Assert.Equal("bois", parameters["label"]!["value"]!.GetValue<string>());
        foreach (var component in new[] { "color_r", "color_g", "color_b" })
        {
            Assert.Equal(0.5m, parameters[component]!["value"]!.GetValue<decimal>());
            Assert.Equal(0, parameters[component]!["min"]!.GetValue<int>());
            Assert.Equal(1, parameters[component]!["max"]!.GetValue<int>());
        }
    }

    [Fact]
    public void Parameters_GiveAnAppearanceItsPlaceInTheList()
    {
        var parameters = ContentEntryDefaults.Parameters("appearance", "Corde", order: 7);
        Assert.Equal(7, parameters["order"]!["value"]!.GetValue<int>());
        Assert.Equal(1, parameters["order"]!["min"]!.GetValue<int>());
        Assert.Equal(100, parameters["order"]!["max"]!.GetValue<int>());
    }

    [Fact]
    public void Parameters_KeepTheLabelOnlyForCategoriesThatNeedNothingElse()
        => Assert.Single(
            ContentEntryDefaults.Parameters("simulation", "Veille").Select(pair => pair.Key));

    /// <summary>
    /// The whole create flow, as the panel runs it: build the id, build the
    /// parameters, add, save. The catalog must accept the file and the entry must
    /// read back, otherwise the button would produce a refusal instead of an entry.
    /// </summary>
    [Fact]
    public void AnEntryCreatedByThePanel_PassesTheCatalogAndComesBackReadable()
    {
        var ids = ShippedIds();
        var path = Path.Combine(Path.GetTempPath(),
            "Libert.NewEntry", Guid.NewGuid().ToString("N"), "document.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, RepoDocument());

        var opened = ContentEditor.Load(File.ReadAllText(path));
        Assert.True(opened.IsSuccess);
        var editor = opened.Value;

        var id = ContentEntryDefaults.SuggestId("Bois", "item", ids);
        var added = editor.AddEntry(id, "item", "prehistoire.era.base",
            ContentEntryDefaults.Parameters("item", "Bois"));
        Assert.True(added.IsSuccess, added.Error?.Message);

        var saved = editor.Save(path);
        Assert.True(saved.IsSuccess, saved.Error?.Message);

        var reloaded = ContentEditor.Load(File.ReadAllText(path));
        Assert.True(reloaded.IsSuccess);
        var catalog = ContentCatalog.Load(reloaded.Value.Serialize());
        Assert.True(catalog.IsSuccess, catalog.Error?.Message);

        Assert.True(reloaded.Value.Contains("prehistoire.item.bois"));
        Assert.Contains("bois", File.ReadAllText(path));
    }
}
