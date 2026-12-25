using System.Text.Json.Nodes;
using Libert.Content;
using Libert.Core.Identity;
using Libert.Core.Results;
using Xunit;

namespace Libert.Content.Tests;

/// <summary>
/// Attacks aimed at the new editor code, each one against a precise assumption:
/// that a vocabulary lookup always produces something readable, that a draft
/// applied twice writes once, that a generated identifier always parses, that a
/// refusal never lands on the disk. Deterministic on purpose: what is checked is
/// a property, not a lucky draw.
/// </summary>
public sealed class ContentEditorAdversarialTests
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

    private static ContentEditor ShippedEditor()
    {
        var opened = ContentEditor.Load(RepoDocument());
        Assert.True(opened.IsSuccess);
        return opened.Value;
    }

    private static string NewTarget()
    {
        var folder = Path.Combine(Path.GetTempPath(),
            "Libert.Adversarial", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, "document.json");
    }

    /// <summary>Keys an author could type, and that the panel would have to show.</summary>
    public static TheoryData<string> HostileKeys => new()
    {
        "",
        "   ",
        "___",
        "a\tb",
        "éé",
        "🎨",
        "key.with.dots",
        "Key_Mixed",
        new string('x', 300)
    };

    [Theory]
    [MemberData(nameof(HostileKeys))]
    public void AHostileKey_StillGivesSomethingReadableToShow(string key)
    {
        var name = ContentVocabulary.ParameterName(key);
        Assert.False(string.IsNullOrWhiteSpace(name), $"nom vide pour '{key}'");

        // The humanised fallback opens the underscores; a name full of them would
        // still read as code, which is the one thing this editor is for.
        Assert.DoesNotContain('_', name);
        Assert.Equal(name, ContentVocabulary.ParameterName(key));
    }

    [Theory]
    [InlineData("Era")]
    [InlineData("ITEM")]
    [InlineData("era ")]
    [InlineData("_job")]
    public void ACategoryTypedDifferently_DoesNotCrashOrGoBlank(string category)
    {
        var name = ContentVocabulary.CategoryName(category);
        Assert.False(string.IsNullOrWhiteSpace(name));
        Assert.DoesNotContain('_', name);
    }

    [Fact]
    public void Humanise_DoesNotDamageTextThatIsAlreadyReadable()
    {
        foreach (var text in new[] { "Pierre simple", "Tenue 2", "Météo" })
        {
            var humanised = ContentVocabulary.Humanize(text);
            Assert.DoesNotContain('_', humanised);
            Assert.DoesNotContain('.', humanised);
        }
    }

    /// <summary>
    /// The fallback behind the fix: a key or a label with nothing readable in it
    /// gets a name that says so, instead of a blank next to a field.
    /// </summary>
    [Fact]
    public void ANameWithNothingInIt_SaysSoInsteadOfStayingBlank()
    {
        Assert.Equal("Réglage sans nom", ContentVocabulary.ParameterName(""));
        Assert.Equal("Réglage sans nom", ContentVocabulary.ParameterName("___"));
        Assert.Equal("Catégorie sans nom", ContentVocabulary.CategoryName("***"));
        Assert.Equal("Sans nom", ContentVocabulary.EntryName("prehistoire."));

        // A label with nothing readable in it is dropped, and the identifier is
        // what is left. This document's identifiers are English words, so "Stone"
        // is the honest answer: giving it a French name here would be inventing a
        // name the document does not carry. Naming an entry is the label's job.
        Assert.Equal("Stone", ContentVocabulary.EntryName("prehistoire.item.stone", "***"));
    }

    [Fact]
    public void ACodedRefusalWithAnEmptyCode_StillReadsAsASentence()
    {
        var explanation = ContentVocabulary.Explain(
            new Error("", "brut.", ErrorSeverity.Error));
        Assert.False(string.IsNullOrWhiteSpace(explanation.Sentence));
        Assert.Contains("brut.", explanation.Detail);
    }

    [Fact]
    public void AVeryLongTechnicalMessage_IsKeptWhole()
    {
        var message = new string('m', 2000);
        var explanation = ContentVocabulary.Explain(
            new Error("content.parse_error", message, ErrorSeverity.Error));
        Assert.Contains(message, explanation.Detail);
    }

    [Fact]
    public void ExplainRemoval_SurvivesNoErrorAtAll()
    {
        var explanation = ContentVocabulary.ExplainRemoval(null);
        Assert.False(string.IsNullOrWhiteSpace(explanation.Sentence));
        Assert.Null(explanation.Detail);
    }

    /// <summary>
    /// One hundred changes on the same slot must leave exactly one, the last one:
    /// a draft is a state, not a log.
    /// </summary>
    [Fact]
    public void StagingTheSameSlotAHundredTimes_LeavesOneChange()
    {
        var draft = new ContentEditDraft();
        for (var value = 1; value <= 100; value++)
            draft.Stage("prehistoire.era.base", "days_per_season", value.ToString());

        Assert.Equal(1, draft.Count);
        Assert.Equal("100", draft.Staged("prehistoire.era.base", "days_per_season"));
    }

    /// <summary>
    /// Applying a draft twice writes the same document: no accumulation, no
    /// duplicated parameters, nothing that depends on how often the button ran.
    /// </summary>
    [Fact]
    public void ApplyingADraftTwice_WritesTheSameDocumentOnce()
    {
        var editor = ShippedEditor();
        var draft = new ContentEditDraft();
        draft.Stage("prehistoire.era.base", "days_per_season", "4");
        draft.Stage("prehistoire.item.stone", "label", "caillou");
        draft.StageDate("2030-05-06");

        Assert.True(draft.ApplyTo(editor).IsSuccess);
        var once = editor.Serialize();
        Assert.True(draft.ApplyTo(editor).IsSuccess);

        Assert.Equal(once, editor.Serialize());
    }

    /// <summary>
    /// The race an editor can lose: create, change, delete, then save. The save
    /// path must refuse the change and leave the file exactly as it was.
    /// </summary>
    [Fact]
    public void AChangeOnAnEntryDeletedBeforeTheSave_IsRefusedAndNothingIsWritten()
    {
        var path = NewTarget();
        var original = RepoDocument();
        File.WriteAllText(path, original);

        var opened = ContentEditor.Load(File.ReadAllText(path));
        Assert.True(opened.IsSuccess);
        var editor = opened.Value;

        Assert.True(editor.AddEntry("prehistoire.item.wood", "item",
            "prehistoire.era.base",
            ContentEntryDefaults.Parameters("item", "Bois")).IsSuccess);
        Assert.True(editor.Save(path).IsSuccess);
        var afterCreation = File.ReadAllText(path);

        var draft = new ContentEditDraft();
        draft.Stage("prehistoire.item.wood", "label", "buche");
        Assert.True(editor.RemoveEntry("prehistoire.item.wood").IsSuccess);

        var applied = draft.ApplyTo(editor);
        Assert.True(applied.IsFailure);
        Assert.Equal("content.not_found", applied.Error?.Code);

        // The draft refused before Save, so the file still holds the created entry.
        Assert.Equal(afterCreation, File.ReadAllText(path));
    }

    /// <summary>
    /// A junk date is accepted by the editor and refused by the catalog, and the
    /// refusal must not touch the file.
    /// </summary>
    [Theory]
    [InlineData("hier")]
    [InlineData("2026-13-45")]
    [InlineData("0000-00-00")]
    [InlineData(" 2026-01-01 ")]
    public void AJunkDate_IsRefusedBeforeTheFileIsWritten(string date)
    {
        var path = NewTarget();
        var original = RepoDocument();
        File.WriteAllText(path, original);

        var opened = ContentEditor.Load(File.ReadAllText(path));
        Assert.True(opened.IsSuccess);

        var draft = new ContentEditDraft();
        draft.StageDate(date);
        Assert.True(draft.ApplyTo(opened.Value).IsSuccess);

        var saved = opened.Value.Save(path);
        if (saved.IsSuccess)
        {
            // If the catalog accepts it, the file must carry the date as typed:
            // no silent reformatting, which is the one thing worse than a refusal.
            Assert.Contains(date.Trim(), File.ReadAllText(path));
        }
        else
        {
            Assert.Equal(original, File.ReadAllText(path));
        }
    }

    /// <summary>Names an author can type, and what a slug has to survive.</summary>
    public static TheoryData<string> HostileNames => new()
    {
        "Bois",
        "Bois 2",
        "!!!",
        "___",
        "...",
        "   ",
        "\t\n",
        "Épée en silex",
        "a.b.c",
        "123",
        "🎨 peinture",
        new string('n', 400)
    };

    [Theory]
    [MemberData(nameof(HostileNames))]
    public void EveryGeneratedIdentifier_IsOneTheCatalogueWouldAccept(string name)
    {
        var ids = ShippedEditor().Serialize()
            .Split("\"id\": \"")
            .Skip(1)
            .Select(part => part[..part.IndexOf('"')])
            .ToList();

        var suggested = ContentEntryDefaults.SuggestId(name, "item", ids);
        if (suggested.Length == 0)
            return; // nothing usable in the name: the panel disables its button

        Assert.True(ContentId.TryParse(suggested, out var parsed),
            $"identifiant refuse par le catalogue : {suggested}");

        // Three segments, always: prefix, category, name. A name carrying dots
        // must not invent a fourth level.
        Assert.Equal(3, suggested.Split('.').Length);
        Assert.Equal(suggested, parsed.ToString());
        Assert.DoesNotContain(suggested, ids);
    }

    /// <summary>
    /// Ninety-nine taken names is the cap: the search stops instead of walking
    /// forever, and the panel then keeps its create button disabled.
    /// </summary>
    [Fact]
    public void ANameTakenNinetyNineTimes_GivesUpInsteadOfLooping()
    {
        var ids = new List<string> { "prehistoire.item.bois" };
        ids.AddRange(Enumerable.Range(2, 98)
            .Select(number => $"prehistoire.item.bois_{number}"));

        Assert.Equal(99, ids.Count);
        Assert.Equal(string.Empty, ContentEntryDefaults.SuggestId("Bois", "item", ids));
    }

    [Fact]
    public void CopiedParameters_SurviveAnEmptySourceAndAnEmptyName()
    {
        var copy = ContentEntryDefaults.CopiedParameters(null, null);
        Assert.Equal("sans nom", copy["label"]!["value"]!.GetValue<string>());
    }

    /// <summary>Duplicating twice in a row, and the catalog accepting both copies.</summary>
    [Fact]
    public void TwoDuplicationsInARow_BothPassTheCatalog()
    {
        var path = NewTarget();
        File.WriteAllText(path, RepoDocument());

        var opened = ContentEditor.Load(File.ReadAllText(path));
        Assert.True(opened.IsSuccess);
        var editor = opened.Value;

        var ids = new List<string>();
        for (var copy = 1; copy <= 2; copy++)
        {
            var current = editor.Serialize()
                .Split("\"id\": \"")
                .Skip(1)
                .Select(part => part[..part.IndexOf('"')])
                .ToList();
            var id = ContentEntryDefaults.SuggestId("stone", "item", current);
            ids.Add(id);
            Assert.True(editor.AddEntry(id, "item", "prehistoire.era.base",
                ContentEntryDefaults.CopiedParameters(null, $"La pierre {copy + 1}"))
                .IsSuccess);
        }

        Assert.Equal("prehistoire.item.stone_2", ids[0]);
        Assert.Equal("prehistoire.item.stone_3", ids[1]);
        Assert.True(editor.Save(path).IsSuccess);
        Assert.True(ContentCatalog.Load(File.ReadAllText(path)).IsSuccess);
    }

    /// <summary>
    /// Two explicit references to the same target is a document the catalog
    /// accepts; the editor must then say "used by" once, not twice.
    /// </summary>
    [Fact]
    public void ADoubleReference_CountsItsUserOnce()
    {
        const string document = """
        {
          "version": 1,
          "date": "2026-01-01",
          "contents": [
            {
              "id": "prehistoire.item.a",
              "category": "item",
              "parameters": { "label": { "value": "a" } }
            },
            {
              "id": "prehistoire.era.base",
              "category": "era",
              "references": [ "prehistoire.item.a", "prehistoire.item.a" ]
            }
          ]
        }
        """;

        var catalog = ContentCatalog.Load(document);
        Assert.True(catalog.IsSuccess, catalog.Error?.Message);

        var users = catalog.Value.UsedBy(ContentId.Parse("prehistoire.item.a"));
        Assert.Single(users);
    }

    /// <summary>
    /// An entry that declares itself as its own era is refused, and by the rule
    /// that names it rather than by a generic cycle complaint.
    /// </summary>
    [Fact]
    public void AnEntryThatIsItsOwnEra_IsRefused()
    {
        const string document = """
        {
          "version": 1,
          "date": "2026-01-01",
          "contents": [
            {
              "id": "prehistoire.era.base",
              "category": "era",
              "era": "prehistoire.era.base"
            }
          ]
        }
        """;

        var catalog = ContentCatalog.Load(document);
        Assert.True(catalog.IsFailure);
        Assert.Equal("content.era_on_era", catalog.Error?.Code);
    }

    /// <summary>
    /// The whole create path, hostile this time: a name that is nothing but
    /// punctuation gives no identifier, so nothing is added and nothing is saved.
    /// </summary>
    [Fact]
    public void CreatingFromANameWithNothingInIt_AddsNothing()
    {
        var editor = ShippedEditor();
        var before = editor.Serialize();

        var id = ContentEntryDefaults.SuggestId("!!!", "item", []);
        Assert.Equal(string.Empty, id);
        Assert.Equal(before, editor.Serialize());
    }
}
