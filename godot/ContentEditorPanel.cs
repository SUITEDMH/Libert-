using System.Text.Json.Nodes;
using Godot;
using Libert.Content;
using Libert.Core.Results;

namespace Libert.Host;

/// <summary>
/// In-game editor of the versioned content document (ROADMAP: internal
/// content editor). The panel shows every entry and its parameters,
/// lets the values change, and saves through the same ContentEditor the
/// CLI uses: every rule of the catalog runs before a byte is written,
/// a refusal is shown in red and leaves the file untouched. What the
/// running session already loaded keeps its values until the next
/// start, which the status line says out loud.
/// </summary>
public partial class ContentEditorPanel : PanelContainer
{
    private readonly string _documentPath;
    private ContentEditor? _editor;
    private JsonNode? _display;

    private readonly Label _title = new();
    private readonly ItemList _entries = new();
    private readonly VBoxContainer _parameters = new();
    private readonly Label _status = new();
    private readonly List<(string Key, string Original, LineEdit Field)> _rows = [];
    private long _selectedIndex = -1;

    public ContentEditorPanel(string documentPath)
    {
        _documentPath = documentPath;

        AnchorLeft = 1f;
        AnchorRight = 1f;
        OffsetLeft = -500f;
        OffsetRight = -16f;
        OffsetTop = 96f;
        OffsetBottom = -16f;
        GrowHorizontal = GrowDirection.End;

        var style = new StyleBoxFlat
        {
            BgColor = new Color(0.07f, 0.08f, 0.10f, 0.95f),
            BorderColor = new Color(0.35f, 0.45f, 0.60f, 0.9f),
            BorderWidthLeft = 2,
            BorderWidthTop = 2,
            BorderWidthRight = 2,
            BorderWidthBottom = 2,
            ContentMarginLeft = 12,
            ContentMarginRight = 12,
            ContentMarginTop = 10,
            ContentMarginBottom = 12
        };
        AddThemeStyleboxOverride("panel", style);

        var column = new VBoxContainer();
        AddChild(column);

        _title.Text = "Contenu";
        _title.AddThemeFontSizeOverride("font_size", 18);
        column.AddChild(_title);

        _entries.CustomMinimumSize = new Vector2(0, 240);
        _entries.SizeFlagsVertical = SizeFlags.ExpandFill;
        _entries.ItemSelected += index => SelectEntry(index);
        column.AddChild(_entries);

        var scroll = new ScrollContainer
        {
            CustomMinimumSize = new Vector2(0, 200),
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        scroll.AddChild(_parameters);
        _parameters.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        column.AddChild(scroll);

        var save = new Button { Text = "Enregistrer (validation complète)" };
        save.Pressed += OnSavePressed;
        column.AddChild(save);

        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _status.CustomMinimumSize = new Vector2(0, 40);
        _status.AddThemeColorOverride("font_color",
            new Color(0.85f, 0.9f, 0.95f));
        column.AddChild(_status);

        Hide();
    }

    /// <summary>Entries currently shown, for the test hooks' logs.</summary>
    public int EntryCount => _display?["contents"] is JsonArray list
        ? list.Count
        : 0;

    /// <summary>Re-reads the document and refills the entry list.</summary>
    public bool Refresh()
    {
        string json;
        try
        {
            json = File.ReadAllText(_documentPath);
        }
        catch (Exception exception)
        {
            _status.Text = $"lecture impossible : {exception.Message}";
            return false;
        }

        var loaded = ContentEditor.Load(json);
        if (loaded.IsFailure)
        {
            _status.Text = $"{loaded.Error?.Code} - {loaded.Error?.Message}";
            return false;
        }

        _editor = loaded.Value;
        _display = JsonNode.Parse(_editor.Serialize());
        _title.Text = $"Contenu - {Path.GetFileName(_documentPath)}"
            + $" (version {_display?["version"]},"
            + $" date {_display?["date"]})";

        _entries.Clear();
        if (_display?["contents"] is JsonArray contents)
        {
            foreach (var node in contents)
            {
                if (node is JsonObject entry)
                    _entries.AddItem(
                        $"{entry["id"]}  ·  {entry["category"]}");
            }
        }

        _selectedIndex = -1;
        ClearChildren(_parameters);
        _rows.Clear();
        _status.Text = $"{EntryCount} entrées, sélectionnez un contenu";
        return true;
    }

    /// <summary>
    /// Collects the visible fields, applies every changed value through
    /// the editor (which re-runs all the rules) and saves. The result
    /// carries the exact refusal code when the file must not change.
    /// </summary>
    public Result ApplyChanges()
    {
        if (_editor is null)
            return Result.Failure(new Libert.Core.Results.Error(
                "content.editor_closed", "Aucun document ouvert.",
                ErrorSeverity.Error));

        foreach (var (key, original, field) in _rows)
        {
            if (field.Text == original)
                continue;
            var set = _editor.SetParameter(
                CurrentEntryId() ?? string.Empty, key, field.Text);
            if (set.IsFailure)
                return set;
        }

        return _editor.Save(_documentPath);
    }

    /// <summary>Selects an entry and fills its parameter fields.</summary>
    public void SelectEntry(long index)
    {
        _selectedIndex = index;
        ClearChildren(_parameters);
        _rows.Clear();

        if (_display?["contents"] is not JsonArray contents
            || index < 0 || index >= contents.Count
            || contents[(int)index] is not JsonObject entry)
            return;

        var entryId = entry["id"]?.GetValue<string>() ?? string.Empty;
        if (entry["parameters"] is not JsonObject parameters)
        {
            _status.Text = $"{entryId} : aucun paramètre";
            return;
        }

        foreach (var (key, node) in parameters)
        {
            var row = new HBoxContainer();
            var label = new Label
            {
                Text = key,
                CustomMinimumSize = new Vector2(210, 0)
            };
            // Show the parameter's value, not its whole {value,min,max}
            // object: the field is what SetParameter would replace.
            var valueNode = node is JsonObject parameterObject
                ? parameterObject["value"]
                : node;
            var original = valueNode is JsonValue value
                && value.TryGetValue<string>(out var text)
                    ? text
                    : valueNode?.ToJsonString() ?? string.Empty;
            var field = new LineEdit
            {
                Text = original,
                SizeFlagsHorizontal = SizeFlags.ExpandFill
            };
            row.AddChild(label);
            row.AddChild(field);
            _parameters.AddChild(row);
            _rows.Add((key, original, field));
            if (_rows.Count <= 2)
                GD.Print($"[Libert] éditeur ligne : {key} = '{original}'");
        }

        _status.Text = $"{entryId} : {_rows.Count} paramètre(s)";
    }

    /// <summary>Test hook support: selects the entry and stages a value
    /// exactly as a click and a typing session would.</summary>
    public bool StageValue(string entryId, string key, string value)
    {
        if (_display?["contents"] is not JsonArray contents)
            return false;
        for (var index = 0; index < contents.Count; index++)
        {
            if (contents[index] is JsonObject entry
                && entry["id"]?.GetValue<string>() == entryId)
            {
                SelectEntry(index);
                foreach (var (rowKey, _, field) in _rows)
                {
                    if (rowKey == key)
                    {
                        field.Text = value;
                        return true;
                    }
                }

                return false;
            }
        }

        return false;
    }

    private string? CurrentEntryId()
    {
        if (_display?["contents"] is not JsonArray contents
            || _selectedIndex < 0
            || _selectedIndex >= contents.Count
            || contents[(int)_selectedIndex] is not JsonObject entry)
            return null;
        return entry["id"]?.GetValue<string>();
    }

    private void OnSavePressed()
    {
        var saved = ApplyChanges();
        if (saved.IsSuccess)
        {
            _status.Text = "écrit - effet au prochain démarrage";
            _status.AddThemeColorOverride("font_color",
                new Color(0.55f, 0.9f, 0.55f));
            Log("éditeur : écriture acceptée (règles du catalogue)");
            RefreshKeepSelection();
        }
        else
        {
            _status.Text = $"{saved.Error?.Code} - {saved.Error?.Message}";
            _status.AddThemeColorOverride("font_color",
                new Color(1f, 0.55f, 0.5f));
            Log($"éditeur refusé : {saved.Error?.Code}");
        }
    }

    private void RefreshKeepSelection()
    {
        var selected = _selectedIndex;
        if (Refresh() && selected >= 0 && selected < EntryCount)
            SelectEntry(selected);
    }

    private static void ClearChildren(Node parent)
    {
        foreach (var child in parent.GetChildren())
        {
            parent.RemoveChild(child);
            child.QueueFree();
        }
    }

    private static void Log(string line)
        => GD.Print($"[Libert] {line}");
}
