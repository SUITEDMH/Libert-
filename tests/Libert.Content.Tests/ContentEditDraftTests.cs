using Libert.Content;
using Xunit;

namespace Libert.Content.Tests;

/// <summary>
/// The changes waiting for a save. These tests are what the editor panel cannot
/// be without a running game, and they cover the two promises that matter: what
/// you changed on one entry survives a look at another, and a refusal stops
/// before anything reaches the disk.
/// </summary>
public sealed class ContentEditDraftTests
{
    private const string Era = "prehistoire.era.base";
    private const string Speed = "wander_speed_per_second";
    private const string Stone = "prehistoire.item.stone";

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

    private static string NewTarget()
    {
        var folder = Path.Combine(Path.GetTempPath(),
            "Libert.ContentDraft", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, "document.json");
    }

    [Fact]
    public void StagingAValue_CountsItAndGivesItBack()
    {
        var draft = new ContentEditDraft();
        Assert.True(draft.IsEmpty);

        draft.Stage(Era, Speed, "9");

        Assert.Equal(1, draft.Count);
        Assert.False(draft.IsEmpty);
        Assert.Equal("9", draft.Staged(Era, Speed));
        Assert.Null(draft.Staged(Era, "days_per_season"));
    }

    [Fact]
    public void StagingTheSameSlotTwice_KeepsTheLastValue()
    {
        var draft = new ContentEditDraft();
        draft.Stage(Era, Speed, "9");
        draft.Stage(Era, Speed, "12");

        Assert.Equal(1, draft.Count);
        Assert.Equal("12", draft.Staged(Era, Speed));
    }

    [Fact]
    public void StagingAnEmptyIdentifier_IsIgnored()
    {
        var draft = new ContentEditDraft();
        draft.Stage("", Speed, "9");
        draft.Stage(Era, "  ", "9");

        Assert.True(draft.IsEmpty);
    }

    [Fact]
    public void TouchedEntries_ListsEachEntryOnce()
    {
        var draft = new ContentEditDraft();
        draft.Stage(Era, Speed, "9");
        draft.Stage(Era, "days_per_season", "4");
        draft.Stage(Stone, "label", "caillou");

        var touched = draft.TouchedEntries().OrderBy(id => id).ToArray();

        Assert.Equal(2, touched.Length);
        Assert.Contains(Era, touched);
        Assert.Contains(Stone, touched);
    }

    [Fact]
    public void StagingADate_CountsAsOneChange()
    {
        var draft = new ContentEditDraft();
        draft.StageDate("2026-12-25");

        Assert.Equal(1, draft.Count);
        Assert.False(draft.IsEmpty);
        Assert.Equal("2026-12-25", draft.Date);

        draft.StageDate("2026-12-26");
        Assert.Equal(1, draft.Count);
        Assert.Equal("2026-12-26", draft.Date);
    }

    [Fact]
    public void StagingAnEmptyDate_IsIgnored()
    {
        var draft = new ContentEditDraft();
        draft.StageDate("   ");
        Assert.True(draft.IsEmpty);
        Assert.Null(draft.Date);
    }

    /// <summary>The date travels with the rest: one save writes both.</summary>
    [Fact]
    public void AStagedDate_ReachesTheFile()
    {
        var document = ContentEditor.Load(RepoDocument());
        Assert.True(document.IsSuccess);

        var draft = new ContentEditDraft();
        draft.StageDate("2030-01-02");

        Assert.True(draft.ApplyTo(document.Value).IsSuccess);
        var path = NewTarget();
        Assert.True(document.Value.Save(path).IsSuccess);

        Assert.Contains("2030-01-02", File.ReadAllText(path));
    }

    [Fact]
    public void Clear_ForgetsEverything()
    {
        var draft = new ContentEditDraft();
        draft.Stage(Era, Speed, "9");
        draft.Clear();

        Assert.True(draft.IsEmpty);
        Assert.Null(draft.Staged(Era, Speed));
    }

    /// <summary>
    /// The values the panel's widgets produce, in the text the editor parses:
    /// a whole number, a decimal, a label. Saving must accept all three, which
    /// proves the widgets do not invent a format the catalog refuses.
    /// </summary>
    [Fact]
    public void ValuesTypedInThePanel_AreAcceptedByTheCatalog()
    {
        var document = ContentEditor.Load(RepoDocument());
        Assert.True(document.IsSuccess);
        var editor = document.Value;

        var draft = new ContentEditDraft();
        draft.Stage(Era, Speed, "9");
        draft.Stage(Era, "storm_incident_chance", "0.25");
        draft.Stage(Stone, "label", "caillou");

        var applied = draft.ApplyTo(editor);
        Assert.True(applied.IsSuccess, applied.Error?.Message);

        var path = NewTarget();
        var saved = editor.Save(path);
        Assert.True(saved.IsSuccess, saved.Error?.Message);

        var written = ContentEditor.Load(File.ReadAllText(path));
        Assert.True(written.IsSuccess);
        var text = written.Value.Serialize();
        Assert.Contains("\"caillou\"", text);
        Assert.Contains("0.25", text);
    }

    /// <summary>
    /// A refusal must come before the write. The draft applies what it can, so the
    /// in-memory document may already carry the first change; what matters is that
    /// nothing is saved and the file on disk is the one that was there before.
    /// </summary>
    [Fact]
    public void ApplyTo_StopsBeforeTheWriteWhenAnEntryDoesNotExist()
    {
        var path = NewTarget();
        var original = RepoDocument();
        File.WriteAllText(path, original);

        var document = ContentEditor.Load(File.ReadAllText(path));
        Assert.True(document.IsSuccess);

        var draft = new ContentEditDraft();
        draft.Stage(Era, Speed, "9");
        draft.Stage("prehistoire.job.ghost", "label", "fantome");

        var applied = draft.ApplyTo(document.Value);

        Assert.True(applied.IsFailure);
        Assert.Equal("content.not_found", applied.Error?.Code);
        Assert.Equal(original, File.ReadAllText(path));
    }

    /// <summary>
    /// Nothing staged means nothing to apply, and a save that follows is still the
    /// document as it was: the button is disabled in the panel, this is the safety
    /// net under it.
    /// </summary>
    [Fact]
    public void AnEmptyDraft_AppliesNothing()
    {
        var document = ContentEditor.Load(RepoDocument());
        Assert.True(document.IsSuccess);

        var draft = new ContentEditDraft();
        var applied = draft.ApplyTo(document.Value);

        Assert.True(applied.IsSuccess);
        Assert.Equal(document.Value.Serialize().Replace("\r", string.Empty),
            ContentEditor.Load(RepoDocument()).Value!.Serialize().Replace("\r", string.Empty));
    }
}
