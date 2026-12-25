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
        Assert.Equal(1, opened.Value.Problems.Length);
        Assert.Equal("content.out_of_range", opened.Value.Problems[0].Code);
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
        Assert.Equal(16, catalog.Value.Count);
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
        Assert.Equal(1, opened.Problems.Length);

        Assert.True(opened.RemoveEntry("prehistoire.job.repair").IsSuccess);
        Assert.True(opened.Save(target).IsSuccess,
            "sans l'entree fautive, le document doit repasser le catalogue");

        var catalog = ContentCatalog.Load(File.ReadAllText(target));
        Assert.True(catalog.IsSuccess, catalog.Error?.Message);
        Assert.Equal(16, catalog.Value.Count);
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
