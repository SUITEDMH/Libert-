using System.Text.Json.Nodes;

namespace Libert.Content;

/// <summary>
/// The internal editor's contract: it only opens documents the catalog
/// accepts, every save re-validates the whole rule set, and a refused
/// save never touches the file.
/// </summary>
public sealed class ContentEditorTests
{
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

    private static string TempFile()
    {
        var folder = Path.Combine(Path.GetTempPath(),
            "Libert.ContentEditor.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, "document.json");
    }

    [Fact]
    public void Load_ADocumentTheCatalogRefuses_CannotOpen()
    {
        var refused = ContentEditor.Load(
            """{ "version": 1, "date": "2026-12-24", "contents": [null] }""");

        Assert.True(refused.IsFailure);
        Assert.Equal("content.invalid_document", refused.Error?.Code);
        Assert.True(ContentEditor.Load("{oops").IsFailure);
        Assert.True(ContentEditor.Load("[]").IsFailure);
    }

    [Fact]
    public void SetParameter_ThenSave_ProducesAValidDocumentWithTheNewValue()
    {
        var source = RepoFile("godot/content/prehistoire.json");
        var target = TempFile();
        var sourceCatalog = ContentCatalog.Load(File.ReadAllText(source));
        Assert.True(sourceCatalog.IsSuccess, sourceCatalog.Error?.Message);
        var editor = ContentEditor.Load(File.ReadAllText(source)).Value;

        Assert.True(editor.SetParameter(
            "prehistoire.era.base", "wander_speed_per_second", "13")
            .IsSuccess);
        Assert.True(editor.Save(target).IsSuccess);

        var catalog = ContentCatalog.Load(File.ReadAllText(target));
        Assert.True(catalog.IsSuccess, catalog.Error?.Message);
        var era = catalog.Value.Get(
            Core.Identity.ContentId.Parse("prehistoire.era.base"));
        Assert.Equal(13m,
            era.Value.Parameter("wander_speed_per_second").Value.Number);
        // The rest of the document survived the roundtrip, including habits and activities.
        Assert.Equal(sourceCatalog.Value.Count, catalog.Value.Count);
    }

    [Fact]
    public void Save_AnInvalidState_LeavesTheFileUntouched()
    {
        var source = RepoFile("godot/content/prehistoire.json");
        var target = TempFile();
        File.Copy(source, target);
        var before = File.ReadAllText(target);
        var editor = ContentEditor.Load(before).Value;

        // A wander speed of0 breaks the era bounds on the next validation.
        Assert.True(editor.SetParameter(
            "prehistoire.era.base", "wander_speed_per_second", "0")
            .IsSuccess);
        var saved = editor.Save(target);

        Assert.True(saved.IsFailure);
        Assert.Equal("content.out_of_range", saved.Error?.Code);
        Assert.Equal(before, File.ReadAllText(target));
    }

    [Fact]
    public void RemoveEntry_AReferencedEntry_IsCaughtBeforeTheWrite()
    {
        var source = RepoFile("godot/content/prehistoire.json");
        var target = TempFile();
        File.Copy(source, target);
        var before = File.ReadAllText(target);
        var editor = ContentEditor.Load(before).Value;

        // The outfit still references the stone: removing it breaks the
        // reference rule and the save must refuse.
        Assert.True(editor.RemoveEntry("prehistoire.item.stone").IsSuccess);
        var saved = editor.Save(target);

        Assert.True(saved.IsFailure);
        Assert.Equal("content.missing_reference", saved.Error?.Code);
        Assert.Equal(before, File.ReadAllText(target));
    }

    [Fact]
    public void UpsertEntry_AddsAndReplaces()
    {
        var source = RepoFile("godot/content/prehistoire.json");
        var sourceCatalog = ContentCatalog.Load(File.ReadAllText(source));
        Assert.True(sourceCatalog.IsSuccess, sourceCatalog.Error?.Message);
        var editor = ContentEditor.Load(File.ReadAllText(source)).Value;

        Assert.True(editor.UpsertEntry(
            "prehistoire.job.test", "job", "prehistoire.era.base").IsSuccess);
        Assert.Equal(sourceCatalog.Value.Count + 1,
            ContentCatalog.Load(editor.Serialize()).Value.Count);

        Assert.True(editor.UpsertEntry(
            "prehistoire.job.test", "item").IsSuccess);
        var catalog = ContentCatalog.Load(editor.Serialize()).Value;
        Assert.Equal(sourceCatalog.Value.Count + 1, catalog.Count);
        Assert.Equal(ContentCategory.Item,
            catalog.Get(Libert.Core.Identity.ContentId.Parse(
                "prehistoire.job.test")).Value.Category);

        Assert.True(editor.RemoveEntry("prehistoire.job.test").IsSuccess);
        Assert.Equal(sourceCatalog.Value.Count,
            ContentCatalog.Load(editor.Serialize()).Value.Count);
        Assert.True(editor.RemoveEntry("prehistoire.job.test").IsFailure);
    }

    [Fact]
    public void SetParameter_UnknownEntryOrEmptyKey_IsRefused()
    {
        var source = RepoFile("godot/content/prehistoire.json");
        var editor = ContentEditor.Load(File.ReadAllText(source)).Value;

        Assert.Equal("content.not_found",
            editor.SetParameter("prehistoire.nope", "x", "1").Error?.Code);
        Assert.Equal("content.invalid_parameter",
            editor.SetParameter("prehistoire.era.base", " ", "1").Error?.Code);
        Assert.Equal("content.invalid_id",
            editor.SetParameter("UPPER", "x", "1").Error?.Code);
        Assert.Equal("content.invalid_id",
            editor.RemoveEntry("nope!").Error?.Code);
    }

    [Fact]
    public void Serialize_ThenLoad_KeepsTheSameRules()
    {
        var source = RepoFile("godot/content/prehistoire.json");
        var editor = ContentEditor.Load(File.ReadAllText(source)).Value;

        var reparsed = ContentEditor.Load(editor.Serialize());

        Assert.True(reparsed.IsSuccess, reparsed.Error?.Message);
        Assert.True(editor.Validate().IsSuccess);
    }
}
