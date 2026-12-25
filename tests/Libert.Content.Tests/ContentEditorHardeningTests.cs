using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Libert.Content.Tests;

/// <summary>
/// Third pass over the internal editor, on the side the first tests do not
/// cover: the file it produces and the text it reads. An editor of the source
/// of truth must be predictable (same bytes on every machine, stable when
/// reloaded), atomic (a failed write leaves the document intact) and literal
/// (a value typed by hand is not reinterpreted by the machine locale).
/// </summary>
public sealed class ContentEditorHardeningTests
{
    private const string Era = "prehistoire.era.base";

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

    private static ContentEditor LoadRepo()
        => ContentEditor.Load(
            File.ReadAllText(RepoFile("godot/content/prehistoire.json"))).Value;

    private static string NewFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(),
            "Libert.ContentEditor.Hardening", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    /// <summary>What the editor actually stored under a parameter key.</summary>
    private static (JsonValueKind Kind, decimal Number, string? Text) StoredValue(
        string json, string entryId, string key)
    {
        var root = JsonNode.Parse(json)!.AsObject();
        foreach (var node in root["contents"]!.AsArray())
        {
            if (node is not JsonObject entry
                || entry["id"]?.GetValue<string>() != entryId)
                continue;

            var value = entry["parameters"]![key]!["value"]!;
            return value.GetValueKind() == JsonValueKind.Number
                ? (JsonValueKind.Number, value.GetValue<decimal>(), null)
                : (value.GetValueKind(), 0m, value.GetValue<string>());
        }

        throw new InvalidOperationException($"{entryId} introuvable dans le document");
    }

    [Fact]
    public void Serialize_UsesLineFeedsOnly_AndEndsWithOneNewline()
    {
        // The document is under version control. Windows line endings, or a
        // missing final newline, would make one save a diff of the whole file.
        var json = LoadRepo().Serialize();

        Assert.DoesNotContain("\r", json);
        Assert.EndsWith("\n", json);
        Assert.False(json.EndsWith("\n\n", StringComparison.Ordinal));
    }

    [Fact]
    public void Serialize_IsStableWhenReloaded()
    {
        // Whatever the document looked like on disk, once the editor has
        // written it, writing it again must not change a single byte.
        var once = LoadRepo().Serialize();
        var twice = ContentEditor.Load(once).Value.Serialize();

        Assert.Equal(once, twice);
    }

    [Fact]
    public void Save_WritesExactlyWhatSerializeReturns()
    {
        var editor = LoadRepo();
        var target = Path.Combine(NewFolder(), "document.json");

        Assert.True(editor.Save(target).IsSuccess, "l'enregistrement doit passer");

        Assert.Equal(editor.Serialize(), File.ReadAllText(target));
    }

    [Fact]
    public void Save_Twice_LeavesTheSameBytes()
    {
        var editor = LoadRepo();
        var target = Path.Combine(NewFolder(), "document.json");

        Assert.True(editor.Save(target).IsSuccess);
        var first = File.ReadAllText(target);
        Assert.True(editor.Save(target).IsSuccess);

        Assert.Equal(first, File.ReadAllText(target));
    }

    [Fact]
    public void Save_LeavesNoTemporaryFileBehind()
    {
        var folder = NewFolder();
        var target = Path.Combine(folder, "document.json");

        Assert.True(LoadRepo().Save(target).IsSuccess);

        Assert.Equal([target], Directory.GetFiles(folder));
    }

    [Fact]
    public void Save_IntoAMissingFolder_IsRefused_AndWritesNothing()
    {
        var folder = NewFolder();
        var target = Path.Combine(folder, "absent", "document.json");

        var saved = LoadRepo().Save(target);

        Assert.True(saved.IsFailure);
        Assert.Equal("content.save_failed", saved.Error!.Code);
        Assert.False(File.Exists(target));
        Assert.False(File.Exists(target + ".tmp"));
    }

    [Fact]
    public void Save_ToAnImpossiblePath_IsRefusedWithoutThrowing()
    {
        // The path comes from a command line or a text field: a malformed one
        // must come back as a refusal, like any other, not as a crash.
        var saved = LoadRepo().Save("pa\0th.json");

        Assert.True(saved.IsFailure);
        Assert.Equal("content.save_failed", saved.Error!.Code);
    }

    [Fact]
    public void SetParameter_ReadsJsonNumbers_NotTheMachineLocale()
    {
        // A French machine writes "1,5" and "1 000" by habit. A JSON number has
        // neither: a comma decimal or a group separator must stay text instead
        // of being silently turned into another number.
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("fr-FR");
            var editor = LoadRepo();

            Assert.True(editor.SetParameter(Era, "wander_speed_per_second", "13").IsSuccess);
            Assert.True(editor.SetParameter(Era, "storm_incident_chance", "0.5").IsSuccess);
            Assert.True(editor.SetParameter(Era, "lifespan_years", "1,5").IsSuccess);
            Assert.True(editor.SetParameter(Era, "days_per_season", "1,000").IsSuccess);

            var json = editor.Serialize();

            Assert.Equal((JsonValueKind.Number, 13m, (string?)null),
                StoredValue(json, Era, "wander_speed_per_second"));
            Assert.Equal((JsonValueKind.Number, 0.5m, (string?)null),
                StoredValue(json, Era, "storm_incident_chance"));
            Assert.Equal((JsonValueKind.String, 0m, "1,5"),
                StoredValue(json, Era, "lifespan_years"));
            Assert.Equal((JsonValueKind.String, 0m, "1,000"),
                StoredValue(json, Era, "days_per_season"));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void SetParameter_KeepsTheBoundsOfTheParameter()
    {
        // Only the value moves: a save must not drop the min and max that make
        // the parameter meaningful.
        var editor = LoadRepo();
        Assert.True(editor.SetParameter(Era, "wander_speed_per_second", "13").IsSuccess);

        var root = JsonNode.Parse(editor.Serialize())!.AsObject();
        var era = root["contents"]!.AsArray()
            .OfType<JsonObject>()
            .Single(entry => entry["id"]!.GetValue<string>() == Era);
        var parameter = era["parameters"]!["wander_speed_per_second"]!.AsObject();

        Assert.Equal(1, parameter["min"]!.GetValue<int>());
        Assert.Equal(100, parameter["max"]!.GetValue<int>());
        Assert.Equal(13m, parameter["value"]!.GetValue<decimal>());
    }

    [Fact]
    public void Load_HostileDocuments_AreRefusedWithoutThrowing()
    {
        // Whatever a user pastes in, the editor answers with a Result: an
        // exception escaping here would crash the CLI or the future window.
        string[] hostile =
        [
            string.Empty,
            " ",
            "null",
            "[]",
            "\"text\"",
            "{",
            "{\"version\":}",
            "{\"version\":1,\"date\":\"2026-12-24\",\"contents\":[null]}",
            "{\"version\":1,\"version\":2,\"date\":\"2026-12-24\",\"contents\":[]}",
            new string('[', 200) + new string(']', 200)
        ];

        foreach (var document in hostile)
        {
            var escaped = Record.Exception(() => { _ = ContentEditor.Load(document); });
            Assert.Null(escaped);
        }
    }

    [Fact]
    public void Contains_SeesTheEntriesOfTheDocument()
    {
        var editor = LoadRepo();

        Assert.True(editor.Contains(Era));
        Assert.False(editor.Contains("prehistoire.nope"));
        Assert.False(editor.Contains("UPPER"));
    }
}
