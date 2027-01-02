using System.Text.Json.Nodes;
using Libert.Core.Identity;

namespace Libert.Content.Tests;

/// <summary>
/// The repair door: a document the catalog refuses can be opened, edited and
/// written back, without the editor ever pretending it became valid. The
/// strict door stays strict, and the two doors never mix.
/// </summary>
public sealed class ContentEditorRepairTests
{
    private const string Era = "prehistoire.era.base";
    private const string Speed = "wander_speed_per_second";

    private static string RepoFile(string relative)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, relative);
            if (File.Exists(candidate))
                return candidate;
            directory = directory.Parent!;
        }

        throw new InvalidOperationException($"Fichier introuvable : {relative}");
    }

    private static string RepoDocument()
        => File.ReadAllText(RepoFile("godot/content/prehistoire.json"));

    private static int SourceCount()
    {
        var loaded = ContentCatalog.Load(RepoDocument());
        Assert.True(loaded.IsSuccess, loaded.Error?.Message);
        return loaded.Value.Count;
    }

    private static string NewTarget()
    {
        var folder = Path.Combine(Path.GetTempPath(),
            "Libert.ContentEditor.Repair", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, "document.json");
    }

    /// <summary>A document the catalog refuses, built by the editor itself so
    /// the fixture cannot drift from the rules: the walking speed is put out of
    /// its declared bounds.</summary>
    private static string BrokenDocument()
    {
        var editor = ContentEditor.Load(RepoDocument()).Value;
        Assert.True(editor.SetParameter(Era, Speed, "999").IsSuccess);
        var broken = editor.Serialize();

        Assert.True(ContentEditor.Load(broken).IsFailure,
            "la fixture doit etre refusee par le catalogue");

        return broken;
    }

    [Fact]
    public void LoadForRepair_OpensWhatTheStrictLoadRefuses()
    {
        var broken = BrokenDocument();

        var opened = ContentEditor.LoadForRepair(broken);

        Assert.True(opened.IsSuccess);
        Assert.True(opened.Value.IsRepair);
        var problem = Assert.Single(opened.Value.Problems);
        Assert.Equal("content.out_of_range", problem.Code);
    }

    [Fact]
    public void LoadForRepair_LeavesAValidDocumentWithoutProblems()
    {
        var opened = ContentEditor.LoadForRepair(RepoDocument());

        Assert.True(opened.IsSuccess);
        Assert.True(opened.Value.Problems.IsEmpty);
        Assert.True(opened.Value.IsRepair);
    }

    [Fact]
    public void LoadForRepair_CannotOpenTextTheTreeCannotHelp()
    {
        // A tree editor cannot put back a missing brace: the text itself has to
        // be repaired by hand, and the refusal has to say so instead of throwing.
        Assert.Equal("content.invalid_document",
            ContentEditor.LoadForRepair("{oops").Error?.Code);
        Assert.Equal("content.invalid_document",
            ContentEditor.LoadForRepair("[]").Error?.Code);
        Assert.Equal("content.invalid_document",
            ContentEditor.LoadForRepair(string.Empty).Error?.Code);
    }

    [Fact]
    public void SaveRepair_WritesADocumentThatIsStillRefused()
    {
        var target = NewTarget();
        var opened = ContentEditor.LoadForRepair(BrokenDocument()).Value;

        var saved = opened.SaveRepair(target);

        Assert.True(saved.IsSuccess);
        Assert.True(ContentCatalog.Load(File.ReadAllText(target)).IsFailure,
            "SaveRepair ne rend pas le document valide, il l'ecrit tel quel");
    }

    [Fact]
    public void SaveRepair_OnAStrictlyOpenedDocument_IsRefused()
    {
        // The repair door only opens for a document that came through the
        // repair door: no game code path can write an invalid document.
        var target = NewTarget();
        var strict = ContentEditor.Load(RepoDocument()).Value;

        var saved = strict.SaveRepair(target);

        Assert.Equal("content.repair_required", saved.Error?.Code);
        Assert.False(File.Exists(target));
    }

    [Fact]
    public void Repair_FixTheValue_ThenTheStrictSavePasses()
    {
        // The loop the repair exists for: open refused, fix, save strict.
        var target = NewTarget();
        var opened = ContentEditor.LoadForRepair(BrokenDocument()).Value;

        Assert.True(opened.SetParameter(Era, Speed, "8").IsSuccess);
        Assert.True(opened.Save(target).IsSuccess,
            "le document repare doit passer le catalogue");

        var catalog = ContentCatalog.Load(File.ReadAllText(target));
        Assert.True(catalog.IsSuccess, catalog.Error?.Message);
        Assert.Equal(SourceCount(), catalog.Value.Count);
    }

    [Fact]
    public void Repair_DropTheEntryThatCarriesTheRefusal_ThenTheStrictSavePasses()
    {
        // Second way out of a refusal: drop the entry that carries it. The
        // editor has to keep working on a document it never validated.
        var target = NewTarget();
        var editor = ContentEditor.Load(RepoDocument()).Value;

        // A reference to nothing: the entry carrying it is exactly what a
        // repair has to be able to remove.
        Assert.True(editor.UpsertEntry("prehistoire.job.repair", "job", Era,
            references: new JsonArray("prehistoire.era.absente")).IsSuccess);
        var broken = editor.Serialize();
        Assert.True(ContentEditor.Load(broken).IsFailure,
            "la fixture doit etre refusee par le catalogue");

        var opened = ContentEditor.LoadForRepair(broken).Value;
        Assert.Single(opened.Problems);

        Assert.True(opened.RemoveEntry("prehistoire.job.repair").IsSuccess);
        Assert.True(opened.Save(target).IsSuccess,
            "sans l'entree fautive, le document doit repasser le catalogue");

        var catalog = ContentCatalog.Load(File.ReadAllText(target));
        Assert.True(catalog.IsSuccess, catalog.Error?.Message);
        Assert.Equal(SourceCount(), catalog.Value.Count);
    }

    [Fact]
    public void SetDate_RepairsADocumentTheCatalogRefusedForItsHeader()
    {
        // The one header a repair can need: a document merged by hand can
        // arrive without a date, and nothing else in the tool could write it.
        var target = NewTarget();
        var undated = RepoDocument().Replace(
            "\"date\": \"2026-12-24\"", "\"date\": \"pas-une-date\"",
            StringComparison.Ordinal);
        var opened = ContentEditor.LoadForRepair(undated).Value;

        Assert.True(opened.SetDate("2026-12-24").IsSuccess);
        Assert.True(opened.Save(target).IsSuccess);
        Assert.True(ContentCatalog.Load(File.ReadAllText(target)).IsSuccess);
    }

    [Fact]
    public void SetDate_RefusesAnEmptyDate_AndLeavesTheDocumentAlone()
    {
        var editor = ContentEditor.Load(RepoDocument()).Value;
        var before = editor.Serialize();

        Assert.Equal("content.invalid_parameter",
            editor.SetDate("  ").Error?.Code);
        Assert.Equal(before, editor.Serialize());
    }

    [Fact]
    public void SetDate_AnUnreadableDate_IsCaughtByTheNextSave()
    {
        // Written as given, refused by the catalog: the editor does not guess
        // what a date is, it hands the value to the rule that decides.
        var target = NewTarget();
        var editor = ContentEditor.Load(RepoDocument()).Value;
        Assert.True(editor.SetDate("24/12/2026").IsSuccess);

        var saved = editor.Save(target);

        Assert.Equal("content.invalid_document", saved.Error?.Code);
        Assert.False(File.Exists(target));
    }

    [Fact]
    public void KnownParameterNames_FollowsTheCategory()
    {
        var editor = ContentEditor.Load(RepoDocument()).Value;

        var era = editor.KnownParameterNames("era");
        Assert.Contains("wander_speed_per_second", era);
        // Read without case, like the catalog reads a category. Compared as
        // sequences: ImmutableArray equals by reference, not by content.
        Assert.Equal(era.ToArray(), editor.KnownParameterNames("Era").ToArray());
        // A category with no parameter of that name does not declare it.
        Assert.DoesNotContain("wander_speed_per_second",
            editor.KnownParameterNames("item"));
    }

    [Fact]
    public void KnownParameterNames_AnUnknownCategory_HasNoNames()
    {
        var editor = ContentEditor.Load(RepoDocument()).Value;

        Assert.Empty(editor.KnownParameterNames("categorie-absente"));
    }

    [Fact]
    public void AddEntry_RefusesAnIdThatIsAlreadyTaken()
    {
        var editor = ContentEditor.Load(RepoDocument()).Value;
        var before = editor.Serialize();

        var added = editor.AddEntry(Era, "era");

        Assert.Equal("content.entry_exists", added.Error?.Code);
        Assert.Equal(before, editor.Serialize());
    }

    [Fact]
    public void AddEntry_OnAFreeId_AddsAndSaysSo()
    {
        var editor = ContentEditor.Load(RepoDocument()).Value;

        Assert.True(editor.AddEntry("prehistoire.job.repair", "job", Era).IsSuccess);

        var catalog = ContentCatalog.Load(editor.Serialize());
        Assert.True(catalog.IsSuccess, catalog.Error?.Message);
        Assert.True(catalog.Value.Get(
            ContentId.Parse("prehistoire.job.repair")).IsSuccess);
    }

    [Fact]
    public void UpsertEntry_OnATakenId_StillReplaces()
    {
        // The replace path keeps its name and its behaviour: what the caller
        // does not pass is not kept, and AddEntry is the one that refuses.
        var editor = ContentEditor.Load(RepoDocument()).Value;

        Assert.True(editor.UpsertEntry("prehistoire.job.repair", "job", Era).IsSuccess);
        Assert.True(editor.UpsertEntry("prehistoire.job.repair", "item").IsSuccess);

        var entry = ContentCatalog.Load(editor.Serialize()).Value
            .Get(ContentId.Parse("prehistoire.job.repair")).Value;
        Assert.Equal(ContentCategory.Item, entry.Category);
        Assert.Empty(entry.Parameters);
    }
}
