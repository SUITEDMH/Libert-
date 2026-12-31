using Godot;
using Libert.Persistence.Snapshots;

namespace Libert.Host;

/// <summary>Player-facing save history. Renames always carry the exact snapshot and slot.</summary>
public partial class SaveHistoryPanel : PanelContainer
{
    public event Action<SnapshotInfo, string>? RenameRequested;
    public event Action? Closed;

    private readonly ItemList _saves = new();
    private readonly Label _details = new();
    private readonly Label _status = new();
    private readonly LineEdit _nameInput = new();
    private readonly Button _rename = new();
    private readonly Button _close = new();
    private readonly List<SnapshotInfo> _entries = [];
    private string? _editingSnapshotId;
    private bool _busy;

    public SaveHistoryPanel()
    {
        AnchorRight = 1f;
        AnchorBottom = 1f;
        OffsetLeft = 180f;
        OffsetRight = -180f;
        OffsetTop = 100f;
        OffsetBottom = -100f;
        MouseFilter = MouseFilterEnum.Stop;
        Visible = false;

        var style = new StyleBoxFlat
        {
            BgColor = new Color(0.07f, 0.08f, 0.10f, 0.98f),
            BorderColor = new Color(0.35f, 0.45f, 0.60f, 0.95f),
            BorderWidthLeft = 2,
            BorderWidthTop = 2,
            BorderWidthRight = 2,
            BorderWidthBottom = 2,
            ContentMarginLeft = 18,
            ContentMarginRight = 18,
            ContentMarginTop = 16,
            ContentMarginBottom = 16
        };
        AddThemeStyleboxOverride("panel", style);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 10);
        AddChild(column);

        var title = new Label
        {
            Text = "Historique des sauvegardes"
        };
        title.AddThemeFontSizeOverride("font_size", 22);
        column.AddChild(title);

        var explanation = new Label
        {
            Text = "Choisissez une sauvegarde exacte, puis donnez-lui un nouveau nom. Les noms peuvent se répéter.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        explanation.AddThemeFontSizeOverride("font_size", 13);
        column.AddChild(explanation);

        _saves.CustomMinimumSize = new Vector2(0, 180);
        _saves.SizeFlagsVertical = SizeFlags.ExpandFill;
        _saves.ItemSelected += _ => UpdateDetails();
        column.AddChild(_saves);

        _details.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _details.CustomMinimumSize = new Vector2(0, 48);
        _details.AddThemeFontSizeOverride("font_size", 13);
        column.AddChild(_details);

        _nameInput.MaxLength = SaveName.MaxLength;
        _nameInput.PlaceholderText = "Nouveau nom (64 caractères maximum)";
        _nameInput.TextSubmitted += _ => RequestRename();
        column.AddChild(_nameInput);

        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _status.AddThemeFontSizeOverride("font_size", 13);
        column.AddChild(_status);

        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", 8);
        _rename.Text = "Renommer";
        _rename.Pressed += () => RequestRename();
        actions.AddChild(_rename);
        _close.Text = "Fermer";
        _close.Pressed += () =>
        {
            if (!_busy)
                Closed?.Invoke();
        };
        actions.AddChild(_close);
        column.AddChild(actions);

        SetStatus("F7 rouvre cet historique. Aucun nom n’est modifié sans confirmation.");
        UpdateDetails();
    }

    public int EntryCount => _entries.Count;
    public string StatusText => _status.Text;
    public string NameText => _nameInput.Text;

    public void SetSaveName(string? value) => _nameInput.Text = value ?? string.Empty;

    public SnapshotInfo? SelectedEntry
    {
        get
        {
            var selected = _saves.GetSelectedItems();
            return selected.Length > 0 && selected[0] >= 0 && selected[0] < _entries.Count
                ? _entries[selected[0]]
                : null;
        }
    }

    public void SetEntries(IReadOnlyList<SnapshotInfo> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var selectedId = SelectedEntry?.Id.Value.ToString("D");
        _entries.Clear();
        _entries.AddRange(entries);
        _editingSnapshotId = null;
        _saves.Clear();

        foreach (var entry in _entries)
        {
            var label = $"{entry.Name?.Value ?? "Sans nom"} — slot {entry.SlotId.Value} — "
                + $"{entry.Kind} — {entry.SavedAtUtc.ToLocalTime():dd/MM/yyyy HH:mm}"
                + $" — tick {entry.SimulationInstant.Ticks}";
            var at = _saves.AddItem(label);
            _saves.SetItemTooltip(at, $"Session {entry.SessionId.Value:D} — snapshot {entry.Id.Value:D}");
        }

        if (_entries.Count == 0)
        {
            UpdateDetails();
            return;
        }

        var index = selectedId is null
            ? -1
            : _entries.FindIndex(entry => entry.Id.Value.ToString("D") == selectedId);
        _saves.Select(index >= 0 ? index : 0);
        UpdateDetails();
    }

    public bool SelectSnapshot(SnapshotId snapshotId)
    {
        for (var index = 0; index < _entries.Count; index++)
        {
            if (_entries[index].Id != snapshotId)
                continue;
            _saves.Select(index);
            UpdateDetails();
            return true;
        }

        SetStatus("Cette sauvegarde n’est plus dans l’historique.");
        return false;
    }

    public bool RequestRename()
    {
        if (_busy)
            return false;
        var selected = SelectedEntry;
        if (selected is null)
        {
            SetStatus("Choisissez d’abord une sauvegarde dans l’historique.");
            return false;
        }
        if (!SaveName.TryParse(_nameInput.Text, out var name))
        {
            SetStatus("Nom invalide : utilisez un texte non vide de 64 caractères maximum, sans caractère de contrôle.");
            return false;
        }

        RenameRequested?.Invoke(selected, name.Value);
        return true;
    }

    public void SetBusy(bool busy)
    {
        _busy = busy;
        _saves.MouseFilter = busy ? MouseFilterEnum.Ignore : MouseFilterEnum.Stop;
        _nameInput.Editable = !busy;
        _rename.Disabled = busy;
        _close.Disabled = busy;
        UpdateDetails();
    }

    public void SetStatus(string text) => _status.Text = text;

    private void UpdateDetails()
    {
        var selected = SelectedEntry;
        if (selected is null)
        {
            _details.Text = _entries.Count == 0
                ? "Aucune sauvegarde dans les slots connus."
                : "Aucune sauvegarde sélectionnée.";
            _rename.Disabled = true;
            return;
        }

        _rename.Disabled = _busy;
        _details.Text = $"Snapshot {selected.Id.Value:D}\nSession {selected.SessionId.Value:D}";
        var id = selected.Id.Value.ToString("D");
        if (_editingSnapshotId != id)
        {
            _editingSnapshotId = id;
            _nameInput.Text = selected.Name?.Value ?? string.Empty;
        }
    }
}
