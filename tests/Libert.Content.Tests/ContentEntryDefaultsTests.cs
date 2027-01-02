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
    [InlineData("Bambou", "item", "prehistoire.item.bambou")]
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
        var first = ContentEntryDefaults.SuggestId("Bambou", "item", ids);
        Assert.Equal("prehistoire.item.bambou", first);

        ids.Add(first);
        Assert.Equal("prehistoire.item.bambou_2",
            ContentEntryDefaults.SuggestId("Bambou", "item", ids));

        ids.Add("prehistoire.item.bambou_2");
        Assert.Equal("prehistoire.item.bambou_3",
            ContentEntryDefaults.SuggestId("Bambou", "item", ids));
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

    [Fact]
    public void CopiedParameters_KeepTheValuesAndTheBounds()
    {
        var source = new System.Text.Json.Nodes.JsonObject
        {
            ["label"] = new System.Text.Json.Nodes.JsonObject { ["value"] = "la pierre" },
            ["color_r"] = new System.Text.Json.Nodes.JsonObject
            {
                ["value"] = 0.55m,
                ["min"] = 0,
                ["max"] = 1
            }
        };

        var copy = ContentEntryDefaults.CopiedParameters(source, "La pierre 2");

        Assert.Equal("la pierre 2", copy["label"]!["value"]!.GetValue<string>());
        Assert.Equal(0.55m, copy["color_r"]!["value"]!.GetValue<decimal>());
        Assert.Equal(1, copy["color_r"]!["max"]!.GetValue<int>());
        // The source is untouched: a copy is a copy.
        Assert.Equal("la pierre", source["label"]!["value"]!.GetValue<string>());
    }

    [Fact]
    public void CopiedParameters_WorkFromAnEntryWithoutParameters()
    {
        var copy = ContentEntryDefaults.CopiedParameters(null, "Météo 2");
        Assert.Single(copy);
        Assert.Equal("météo 2", copy["label"]!["value"]!.GetValue<string>());
    }

    /// <summary>
    /// Duplicating the stone, as the panel does: new id from the old name, same
    /// parameters with a new label, add, save. The catalog has to accept it.
    /// </summary>
    [Fact]
    public void ADuplicatedEntry_PassesTheCatalog()
    {
        var ids = ShippedIds();
        var path = Path.Combine(Path.GetTempPath(),
            "Libert.Duplicate", Guid.NewGuid().ToString("N"), "document.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, RepoDocument());

        var opened = ContentEditor.Load(File.ReadAllText(path));
        Assert.True(opened.IsSuccess);
        var editor = opened.Value;

        var id = ContentEntryDefaults.SuggestId("stone", "item", ids);
        Assert.Equal("prehistoire.item.stone_2", id);

        var source = System.Text.Json.Nodes.JsonNode.Parse(
            editor.Serialize())!["contents"]!
            .AsArray()
            .First(node => node!["id"]!.GetValue<string>() == "prehistoire.item.stone")!
            ["parameters"]!.AsObject();

        var added = editor.AddEntry(id, "item", "prehistoire.era.base",
            ContentEntryDefaults.CopiedParameters(source, "La pierre 2"));
        Assert.True(added.IsSuccess, added.Error?.Message);

        Assert.True(editor.Save(path).IsSuccess);
        var text = File.ReadAllText(path);
        Assert.Contains("prehistoire.item.stone_2", text);
        Assert.Contains("la pierre 2", text);
        Assert.True(ContentCatalog.Load(File.ReadAllText(path)).IsSuccess);
    }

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
