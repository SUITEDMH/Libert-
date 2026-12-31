using System.Globalization;
using System.Text.Json.Nodes;
using Godot;
using Libert.Content;
using Libert.Core.Identity;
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
    private ContentCatalog? _catalog;
    private JsonArray? _contents;

    private readonly Label _title = new();
    private readonly Label _subtitle = new();
    private readonly LineEdit _search = new();
    private readonly OptionButton _categories = new();
    private readonly ItemList _entries = new();
    private readonly VBoxContainer _detail = new();
    private readonly VBoxContainer _entryView = new();
    private readonly Button _delete = new();
    private readonly Button _duplicate = new();
    private readonly LineEdit _dateField = new();
    private readonly Button _repair = new();
    private readonly Label _entryTitle = new();
    private readonly Label _usedBy = new();
    private readonly Label _metadata = new();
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

    private readonly record struct EntryRef(
        int Index, string Id, string Category, string Name, int Settings);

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

        // The date of the document, which says when its values were last touched.
        var dateLine = new HBoxContainer();
        dateLine.AddThemeConstantOverride("separation", 8);
        var dateName = new Label
        {
            Text = "Date du fichier",
            CustomMinimumSize = new Vector2(120, 0)
        };
        dateLine.AddChild(dateName);
        _dateField.PlaceholderText = "AAAA-MM-JJ";
        _dateField.CustomMinimumSize = new Vector2(120, 0);
        _dateField.TextChanged += OnDateTyped;
        dateLine.AddChild(_dateField);
        var today = new Button { Text = "Aujourd'hui" };
        today.Pressed += OnTodayPressed;
        dateLine.AddChild(today);
        _repair.Text = "Réparer ce fichier";
        _repair.Visible = false;
        _repair.Pressed += OnRepairPressed;
        dateLine.AddChild(_repair);
        column.AddChild(dateLine);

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

        var listColumn = new VBoxContainer();
        listColumn.AddThemeConstantOverride("separation", 6);
        var add = new Button { Text = "Nouvel élément" };
        add.Pressed += OpenCreator;
        listColumn.AddChild(add);

        _entries.CustomMinimumSize = new Vector2(230, 320);
        _entries.SizeFlagsVertical = SizeFlags.ExpandFill;
        _entries.ItemSelected += OnEntrySelected;
        listColumn.AddChild(_entries);
        body.AddChild(listColumn);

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

        _entryView.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _entryView.AddThemeConstantOverride("separation", 6);
        _detail.AddChild(_entryView);

        var titleLine = new HBoxContainer();
        titleLine.AddThemeConstantOverride("separation", 8);
        _entryTitle.AddThemeFontSizeOverride("font_size", 17);
        _entryTitle.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _entryTitle.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        titleLine.AddChild(_entryTitle);
        _duplicate.Text = "Dupliquer";
        _duplicate.Pressed += OnDuplicatePressed;
        titleLine.AddChild(_duplicate);
        _delete.Text = "Supprimer";
        _delete.Pressed += OnDeletePressed;
        titleLine.AddChild(_delete);
        _entryView.AddChild(titleLine);

        Subtitle(_entryView, _entryId, 11);

        _usedBy.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _usedBy.AddThemeFontSizeOverride("font_size", 11);
        _usedBy.AddThemeColorOverride("font_color", Quiet);
        _entryView.AddChild(_usedBy);

        _metadata.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _metadata.AddThemeFontSizeOverride("font_size", 11);
        _metadata.AddThemeColorOverride("font_color", Quiet);
        _entryView.AddChild(_metadata);

        _swatch.CustomMinimumSize = new Vector2(0, 22);
        _swatch.Visible = false;
        _entryView.AddChild(_swatch);

        _entryView.AddChild(new HSeparator());
        _rows.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _rows.AddThemeConstantOverride("separation", 10);
        _entryView.AddChild(_rows);

        BuildCreator(_detail);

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

    /// <summary>Declared provenance and labels of the selected entry.</summary>
    public string MetadataText => _metadata.Text;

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
        ForgetPendingRemoval();
        var category = entry["category"]?.GetValue<string>() ?? string.Empty;
        var label = entry["parameters"] is JsonObject parameters
            ? parameters["label"] is JsonObject labelObject
                ? labelObject["value"]?.GetValue<string>()
                : null
            : null;

        _entryTitle.Text = DisplayName(_selectedId ?? string.Empty, entry);
        _usedBy.Text = UsedByLine(_selectedId);
        _entryId.Text = $"{ContentVocabulary.CategoryName(category)}"
            + (string.IsNullOrWhiteSpace(_selectedId)
                ? string.Empty
                : $" · {_selectedId}");
        _metadata.Text = MetadataLine(_selectedId);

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

    /// <summary>Uses declared localization when the catalog has it, with a repair-safe fallback.</summary>
    private string DisplayName(string id, JsonObject entry)
    {
        if (_catalog is not null && ContentId.TryParse(id, out var contentId))
        {
            var fetched = _catalog.Get(contentId);
            if (fetched.IsSuccess)
                return ContentLocalization.Name(fetched.Value, ContentLocalization.CurrentLocale);
        }

        var label = entry["parameters"] is JsonObject parameters
            && parameters["label"] is JsonObject labelObject
                ? labelObject["value"]?.GetValue<string>()
                : null;
        return ContentVocabulary.EntryName(id, label);
    }

    /// <summary>Shows declared metadata without claiming human validation.</summary>
    private string MetadataLine(string? entryId)
    {
        if (_catalog is null)
            return _editor?.IsRepair == true
                ? "Métadonnées : illisibles pendant la réparation."
                : "Métadonnées : indisponibles.";
        if (entryId is null || !ContentId.TryParse(entryId, out var id))
            return string.Empty;

        var fetched = _catalog.Get(id);
        if (fetched.IsFailure)
            return "Métadonnées : entrée introuvable.";
        var metadata = fetched.Value.Metadata;
        if (metadata is null)
            return "Métadonnées : non déclarées ; provenance et localisation non validées.";

        var labels = string.Join(", ", metadata.Labels
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => $"{pair.Key}: {pair.Value}"));
        return $"Métadonnées : v{metadata.Version} · statut déclaré: {metadata.Status.ToString().ToLowerInvariant()} · "
            + $"{metadata.Provenance.Kind} ({metadata.Provenance.Source})"
            + (labels.Length == 0 ? " · aucune localisation" : $" · {labels}");
    }

    /// <summary>
    /// Who points at the entry on screen. Shown before a removal, because the
    /// catalog refuses to delete a content something still points at and the
    /// refusal alone does not say who.
    /// </summary>
    private string UsedByLine(string? entryId)
    {
        if (_catalog is null || entryId is null
            || !ContentId.TryParse(entryId, out var id))
            return string.Empty;

        var users = _catalog.UsedBy(id);
        if (users.IsEmpty)
            return "Personne ne l'utilise : il peut être supprimé sans rien casser.";

        var names = users.Select(entry => ContentLocalization.Name(
            entry, ContentLocalization.CurrentLocale));
        return "Utilisé par : " + string.Join(", ", names);
    }

    /// <summary>
    /// Selects an entry by identifier and puts the list on it. The test hooks use
    /// it, and so does anything in the host that wants a particular entry shown.
    /// </summary>
    public bool ShowEntry(string entryId)
    {
        if (_contents is null)
            return false;
        for (var index = 0; index < _contents.Count; index++)
        {
            if (_contents[index] is not JsonObject entry
                || entry["id"]?.GetValue<string>() != entryId)
                continue;
            SelectEntry(index);
            RevealSelection(entryId);
            return true;
        }

        return false;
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
