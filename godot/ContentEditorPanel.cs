using System.Globalization;
using System.Text.Json.Nodes;
using Godot;
using Libert.Content;
using Libert.Core.Results;
using CoreError = Libert.Core.Results.Error;

namespace Libert.Host;

/// <summary>
/// In-game editor of the versioned content document, written for someone who does
/// not read code: entries are named in French, numbers are bounded fields with
/// their unit, colours are sliders with a live swatch, and a refusal is a plain
/// sentence with the technical line kept underneath.
/// </summary>
/// <remarks>
/// The rules stay where they were: every change goes through
/// <see cref="ContentEditor.SetParameter"/> and <see cref="ContentEditor.Save"/>,
/// so the catalog validates the whole document before a byte is written. This
/// file only decides what to show and how to read it back.
/// </remarks>
public partial class ContentEditorPanel : PanelContainer
{
    private readonly string _documentPath;
    private ContentEditor? _editor;
    private JsonArray? _contents;

    private readonly Label _title = new();
    private readonly Label _subtitle = new();
    private readonly LineEdit _search = new();
    private readonly OptionButton _categories = new();
    private readonly ItemList _entries = new();
    private readonly VBoxContainer _detail = new();
    private readonly Label _entryTitle = new();
    private readonly Label _entryId = new();
    private readonly ColorRect _swatch = new();
    private readonly VBoxContainer _rows = new();
    private readonly Button _save = new();
    private readonly Button _revert = new();
    private readonly Label _status = new();
    private readonly Label _statusDetail = new();

    /// <summary>Entries currently listed, and where they sit in the document.</summary>
    private readonly List<EntryRef> _visible = [];

    /// <summary>Fields of the entry on screen, so their values can be read back.</summary>
    private readonly List<Row> _currentRows = [];

    /// <summary>
    /// Changes waiting for a save. They live in the content library so that they
    /// have tests: looking at another entry must not throw them away.
    /// </summary>
    private readonly ContentEditDraft _draft = new();

    private string? _selectedId;
    private bool _filling;

    private static readonly Color Good = new(0.55f, 0.9f, 0.55f);
    private static readonly Color Bad = new(1f, 0.55f, 0.5f);
    private static readonly Color Calm = new(0.80f, 0.85f, 0.92f);
    private static readonly Color Quiet = new(0.62f, 0.68f, 0.76f);

    private readonly record struct EntryRef(int Index, string Id, string Category, string Name);

    private sealed class Row
    {
        public required string Key { get; init; }
        public required string Original { get; init; }
        public required Func<string> Read { get; init; }
        public required Action<string> Write { get; init; }
    }

    public ContentEditorPanel(string documentPath)
    {
        _documentPath = documentPath;

        AnchorLeft = 1f;
        AnchorRight = 1f;
        OffsetLeft = -560f;
        OffsetRight = -16f;
        OffsetTop = 96f;
        OffsetBottom = -16f;
        GrowHorizontal = GrowDirection.End;

        var style = new StyleBoxFlat
        {
            BgColor = new Color(0.07f, 0.08f, 0.10f, 0.96f),
            BorderColor = new Color(0.35f, 0.45f, 0.60f, 0.9f),
            BorderWidthLeft = 2,
            BorderWidthTop = 2,
            BorderWidthRight = 2,
            BorderWidthBottom = 2,
            ContentMarginLeft = 14,
            ContentMarginRight = 14,
            ContentMarginTop = 12,
            ContentMarginBottom = 12
        };
        AddThemeStyleboxOverride("panel", style);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 8);
        AddChild(column);

        // Title row: what the panel is, and the way out.
        var head = new HBoxContainer();
        _title.Text = "Contenu du jeu";
        _title.AddThemeFontSizeOverride("font_size", 20);
        _title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        head.AddChild(_title);
        var close = new Button { Text = "Fermer" };
        close.Pressed += Hide;
        head.AddChild(close);
        column.AddChild(head);

        Subtitle(column, _subtitle, 12);

        // Finding an entry: by word, or by kind.
        var find = new HBoxContainer();
        find.AddThemeConstantOverride("separation", 8);
        _search.PlaceholderText = "Chercher un objet, un métier, une tenue...";
        _search.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _search.TextChanged += _ => ApplyFilter();
        find.AddChild(_search);
        _categories.CustomMinimumSize = new Vector2(180, 0);
        _categories.ItemSelected += _ => ApplyFilter();
        find.AddChild(_categories);
        column.AddChild(find);

        // List on the left, fields of the chosen entry on the right.
        var body = new HBoxContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        body.AddThemeConstantOverride("separation", 12);
        column.AddChild(body);

        _entries.CustomMinimumSize = new Vector2(230, 320);
        _entries.SizeFlagsVertical = SizeFlags.ExpandFill;
        _entries.ItemSelected += OnEntrySelected;
        body.AddChild(_entries);

        var detailScroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        body.AddChild(detailScroll);

        _detail.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _detail.AddThemeConstantOverride("separation", 6);
        detailScroll.AddChild(_detail);

        _entryTitle.AddThemeFontSizeOverride("font_size", 17);
        _entryTitle.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _detail.AddChild(_entryTitle);
        Subtitle(_detail, _entryId, 11);

        _swatch.CustomMinimumSize = new Vector2(0, 22);
        _swatch.Visible = false;
        _detail.AddChild(_swatch);

        _detail.AddChild(new HSeparator());
        _rows.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _rows.AddThemeConstantOverride("separation", 10);
        _detail.AddChild(_rows);

        // Saving: only possible when something changed, and always reversible.
        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", 8);
        _save.Text = "Enregistrer";
        _save.Pressed += OnSavePressed;
        buttons.AddChild(_save);
        _revert.Text = "Annuler mes changements";
        _revert.Pressed += OnRevertPressed;
        buttons.AddChild(_revert);
        column.AddChild(buttons);

        Subtitle(column, _status, 13);
        Subtitle(column, _statusDetail, 11);

        Hide();
    }

    /// <summary>Entries currently listed, for the test hooks' logs.</summary>
    public int EntryCount => _contents?.Count ?? 0;

    /// <summary>Re-reads the document and refills the list and the fields.</summary>
    public bool Refresh()
    {
        string json;
        try
        {
            json = File.ReadAllText(_documentPath);
        }
        catch (Exception exception)
        {
            Say(Bad, $"Fichier illisible : {exception.Message}");
            return false;
        }

        var loaded = ContentEditor.Load(json);
        if (loaded.IsFailure)
        {
            Explain(loaded.Error);
            return false;
        }

        _editor = loaded.Value;
        var display = JsonNode.Parse(_editor.Serialize()) as JsonObject;
        _contents = display?["contents"] as JsonArray ?? [];

        var version = display?["version"]?.ToJsonString() ?? "?";
        _subtitle.Text = $"{Path.GetFileName(_documentPath)}"
            + $" · version {version}"
            + (ReadableDate(display?["date"]) is { } date ? $" · {date}" : string.Empty);

        FillCategories();
        ApplyFilter();
        Say(Calm, EntryCount == 1
            ? "1 élément. Choisissez-le, changez ses valeurs, puis Enregistrez."
            : $"{EntryCount} éléments. Choisissez-en un, changez ses valeurs,"
                + " puis Enregistrez.");
        UpdateButtons();
        return true;
    }

    /// <summary>
    /// Applies every staged change through the editor, which re-runs all the rules,
    /// then saves. The result carries the exact refusal when the file must not change.
    /// </summary>
    public Result ApplyChanges()
    {
        if (_editor is null)
            return Result.Failure(new CoreError(
                "content.editor_closed", "Aucun document ouvert.", ErrorSeverity.Error));

        var applied = _draft.ApplyTo(_editor);
        return applied.IsFailure ? applied : _editor.Save(_documentPath);
    }

    /// <summary>Selects an entry and fills its parameter fields.</summary>
    public void SelectEntry(long index)
    {
        if (_contents is null || index < 0 || index >= _contents.Count
            || _contents[(int)index] is not JsonObject entry)
            return;

        _selectedId = entry["id"]?.GetValue<string>();
        var category = entry["category"]?.GetValue<string>() ?? string.Empty;
        var label = entry["parameters"] is JsonObject parameters
            ? parameters["label"] is JsonObject labelObject
                ? labelObject["value"]?.GetValue<string>()
                : null
            : null;

        _entryTitle.Text = ContentVocabulary.EntryName(_selectedId, label);
        _entryId.Text = $"{ContentVocabulary.CategoryName(category)}"
            + (string.IsNullOrWhiteSpace(_selectedId)
                ? string.Empty
                : $" · {_selectedId}");

        ClearChildren(_rows);
        _currentRows.Clear();

        var fields = entry["parameters"] as JsonObject;
        if (fields is null || fields.Count == 0)
        {
            var none = new Label { Text = "Cet élément n'a aucun réglage à changer." };
            none.AddThemeColorOverride("font_color", Quiet);
            _rows.AddChild(none);
            _swatch.Visible = false;
            UpdateButtons();
            return;
        }

        foreach (var (key, node) in fields)
            _rows.AddChild(BuildRow(_selectedId ?? string.Empty, key, node));

        // A value already staged for this entry comes back as it was typed.
        foreach (var row in _currentRows)
        {
            if (_draft.Staged(_selectedId ?? string.Empty, row.Key) is { } pending)
                row.Write(pending);
        }

        UpdateSwatch();
        UpdateButtons();
    }

    /// <summary>
    /// Test hook: selects the entry and stages a value exactly as a click and a
    /// typing session would.
    /// </summary>
    public bool StageValue(string entryId, string key, string value)
    {
        if (_contents is null)
            return false;

        for (var index = 0; index < _contents.Count; index++)
        {
            if (_contents[index] is JsonObject entry
                && entry["id"]?.GetValue<string>() == entryId)
            {
                SelectEntry(index);
                foreach (var row in _currentRows)
                {
                    if (row.Key != key)
                        continue;
                    row.Write(value);
                    Stage(entryId, key, row.Read());
                    return true;
                }

                return false;
            }
        }

        return false;
    }

    private void Stage(string entryId, string key, string value)
    {
        if (_filling)
            return;
        _draft.Stage(entryId, key, value);
        UpdateButtons();
    }

    private void OnEntrySelected(long index)
    {
        if (index < 0 || index >= _visible.Count)
            return;
        SelectEntry(_visible[(int)index].Index);
    }

    private void OnSavePressed()
    {
        var saved = ApplyChanges();
        if (saved.IsSuccess)
        {
            _draft.Clear();
            Say(Good, "Enregistré. Le jeu utilisera ces valeurs au prochain démarrage.");
            _statusDetail.Text = string.Empty;
            Log("éditeur : écriture acceptée (règles du catalogue)");
            var selected = _selectedId;
            Refresh();
            RevealSelection(selected);
            return;
        }

        Explain(saved.Error);
        Log($"éditeur refusé : {saved.Error?.Code}");
    }

    private void OnRevertPressed()
    {
        _draft.Clear();
        var selected = _selectedId;
        Refresh();
        RevealSelection(selected);
        Say(Calm, "Changements annulés. Le fichier n'a pas été touché.");
    }

    /// <summary>Puts the list back on the entry that was being edited.</summary>
    private void RevealSelection(string? entryId)
    {
        if (entryId is null)
            return;
        for (var index = 0; index < _visible.Count; index++)
        {
            if (_visible[index].Id != entryId)
                continue;
            _entries.Select(index);
            SelectEntry(_visible[index].Index);
            return;
        }
    }

    private void UpdateSwatch()
    {
        var red = Component("color_r");
        var green = Component("color_g");
        var blue = Component("color_b");
        if (red is null || green is null || blue is null)
        {
            _swatch.Visible = false;
            return;
        }

        _swatch.Color = new Color(
            (float)Math.Clamp(red.Value, 0, 1),
            (float)Math.Clamp(green.Value, 0, 1),
            (float)Math.Clamp(blue.Value, 0, 1));
        _swatch.Visible = true;
    }

    private double? Component(string key)
    {
        foreach (var row in _currentRows)
        {
            if (row.Key == key)
                return ToDouble(row.Read());
        }

        return null;
    }

    private void UpdateButtons()
    {
        var dirty = _draft.Count;
        _save.Disabled = dirty == 0;
        _revert.Disabled = dirty == 0;
        _save.Text = dirty > 0
            ? $"Enregistrer ({dirty} changement{(dirty > 1 ? "s" : string.Empty)})"
            : "Enregistrer";
    }

    private void Explain(CoreError? error)
    {
        var explanation = ContentVocabulary.Explain(error);
        Say(Bad, explanation.Sentence);
        _statusDetail.Text = explanation.Detail ?? string.Empty;
    }

    private void Say(Color colour, string sentence)
    {
        _status.Text = sentence;
        _status.AddThemeColorOverride("font_color", colour);
        _statusDetail.Text = string.Empty;
    }

    private static void Subtitle(Node parent, Label label, int size)
    {
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", Quiet);
        parent.AddChild(label);
    }

    private static string? ReadableDate(JsonNode? node)
    {
        if (node is null)
            return null;
        var text = AsText(node);
        return DateTime.TryParse(text, CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var date)
            ? date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
            : text;
    }

    private static void ClearChildren(Node parent)
    {
        foreach (var child in parent.GetChildren())
        {
            parent.RemoveChild(child);
            child.QueueFree();
        }
    }

    private static void Log(string line) => GD.Print($"[Libert] {line}");
}
