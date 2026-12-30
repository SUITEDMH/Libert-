using Godot;
using Libert.Persistence.Snapshots;

namespace Libert.Host;

/// <summary>
/// The player-facing choice of an existing save slot. The panel only presents
/// metadata and emits intent; reading and validating the selected snapshot stays
/// in <see cref="Libert.Composition.SessionResume"/>.
/// </summary>
public partial class SlotSelectionPanel : PanelContainer
{
    /// <summary>One slot and the metadata read from it, or the reason it cannot be read.</summary>
    public sealed record SlotChoice
    {
        public SlotChoice(
            SaveSlotId slot,
            IReadOnlyList<SnapshotInfo> saves,
            string? error = null)
        {
            if (slot.IsEmpty)
                throw new ArgumentException("A save slot id is required.", nameof(slot));
            Slot = slot;
            Saves = saves ?? throw new ArgumentNullException(nameof(saves));
            Error = error;
        }

        public SaveSlotId Slot { get; }
        public IReadOnlyList<SnapshotInfo> Saves { get; }
        public string? Error { get; }
    }

    public event Action<string>? ResumeRequested;
    public event Action? NewGameRequested;
    public event Action<string>? LookupRequested;

    private readonly ItemList _slots = new();
    private readonly Label _details = new();
    private readonly Label _status = new();
    private readonly LineEdit _slotInput = new();
    private readonly Button _lookup = new();
    private readonly Button _resume = new();
    private readonly Button _newGame = new();
    private readonly List<SlotChoice> _choices = [];
    private bool _busy;

    public SlotSelectionPanel()
    {
        AnchorRight = 1f;
        AnchorBottom = 1f;
        OffsetLeft = 220f;
        OffsetRight = -220f;
        OffsetTop = 72f;
        OffsetBottom = -72f;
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
            Text = "Reprendre une partie"
        };
        title.AddThemeFontSizeOverride("font_size", 24);
        column.AddChild(title);

        var subtitle = new Label
        {
            Text = "Choisissez exactement le slot à lire. Une sauvegarde refusée ne bascule jamais sur un autre slot.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        subtitle.AddThemeFontSizeOverride("font_size", 13);
        column.AddChild(subtitle);

        _slots.CustomMinimumSize = new Vector2(0, 170);
        _slots.SizeFlagsVertical = SizeFlags.ExpandFill;
        _slots.ItemSelected += _ => UpdateDetails();
        column.AddChild(_slots);

        _details.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _details.CustomMinimumSize = new Vector2(0, 54);
        _details.AddThemeFontSizeOverride("font_size", 13);
        column.AddChild(_details);

        var lookupRow = new HBoxContainer();
        lookupRow.AddThemeConstantOverride("separation", 8);
        _slotInput.PlaceholderText = "Identifiant d’un autre slot";
        _slotInput.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _slotInput.TextSubmitted += _ => RequestLookup(_slotInput.Text);
        lookupRow.AddChild(_slotInput);
        _lookup.Text = "Rechercher";
        _lookup.Pressed += () => RequestLookup(_slotInput.Text);
        lookupRow.AddChild(_lookup);
        column.AddChild(lookupRow);

        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _status.AddThemeFontSizeOverride("font_size", 13);
        _status.AddThemeColorOverride("font_color", new Color(0.80f, 0.85f, 0.92f));
        column.AddChild(_status);

        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", 8);
        _resume.Text = "Reprendre ce slot";
        _resume.Pressed += () => RequestSelectedSlot();
        actions.AddChild(_resume);
        _newGame.Text = "Nouvelle partie";
        _newGame.Pressed += () => RequestNewGame();
        actions.AddChild(_newGame);
        column.AddChild(actions);

        SetStatus("Choisissez un slot, ou demandez une nouvelle partie.");
        UpdateDetails();
    }

    public int ChoiceCount => _choices.Count;
    public string StatusText => _status.Text;

    public string? SelectedSlotId
    {
        get
        {
            var selected = _slots.GetSelectedItems();
            if (selected.Length == 0 || selected[0] < 0 || selected[0] >= _slots.ItemCount)
                return null;
            return _slots.GetItemMetadata(selected[0]).AsString();
        }
    }

    /// <summary>Replaces the visible choices, keeping the current selection when possible.</summary>
    public void SetChoices(IReadOnlyList<SlotChoice> choices)
    {
        ArgumentNullException.ThrowIfNull(choices);
        var selected = SelectedSlotId;
        _choices.Clear();
        foreach (var choice in choices)
        {
            ArgumentNullException.ThrowIfNull(choice);
            var existing = _choices.FindIndex(item =>
                string.Equals(item.Slot.Value, choice.Slot.Value, StringComparison.Ordinal));
            if (existing >= 0)
                _choices[existing] = choice;
            else
                _choices.Add(choice);
        }
        FillSlots(selected);
    }

    /// <summary>Adds a slot discovered by the host, or refreshes its metadata.</summary>
    public void AddOrUpdateChoice(SlotChoice choice, bool select = true)
    {
        ArgumentNullException.ThrowIfNull(choice);
        var existing = _choices.FindIndex(item =>
            string.Equals(item.Slot.Value, choice.Slot.Value, StringComparison.Ordinal));
        if (existing >= 0)
            _choices[existing] = choice;
        else
            _choices.Add(choice);

        if (select || _slots.ItemCount == 0)
            FillSlots(choice.Slot.Value);
        else
            FillSlots(SelectedSlotId);
    }

    /// <summary>Selects a known slot without guessing when the id is absent.</summary>
    public bool SelectSlot(string slotId)
    {
        for (var index = 0; index < _slots.ItemCount; index++)
        {
            if (!string.Equals(_slots.GetItemMetadata(index).AsString(), slotId,
                    StringComparison.Ordinal))
                continue;
            _slots.Select(index);
            UpdateDetails();
            return true;
        }

        SetStatus($"Le slot '{slotId}' n’est pas dans la liste.");
        return false;
    }

    /// <summary>Emits the selected slot only when it is readable and non-empty.</summary>
    public bool RequestSelectedSlot()
    {
        if (_busy)
            return false;
        var slotId = SelectedSlotId;
        var choice = FindChoice(slotId);
        if (choice is null || choice.Error is not null || choice.Saves.Count == 0)
        {
            SetStatus("Ce slot ne contient aucune sauvegarde lisible à reprendre.");
            return false;
        }

        ResumeRequested?.Invoke(choice.Slot.Value);
        return true;
    }

    public void RequestNewGame()
    {
        if (!_busy)
            NewGameRequested?.Invoke();
    }

    /// <summary>Validates an id before asking the host to read that exact slot.</summary>
    public bool RequestLookup(string text)
    {
        if (_busy)
            return false;
        if (!SaveSlotId.TryParse(text, out var slot))
        {
            SetStatus("Identifiant de slot invalide : utilisez un identifiant non vide, sans espace autour.");
            return false;
        }

        LookupRequested?.Invoke(slot.Value);
        return true;
    }

    public void SetStatus(string text)
    {
        _status.Text = text;
    }

    /// <summary>Prevents a second choice while the host is reading or validating one.</summary>
    public void SetBusy(bool busy)
    {
        _busy = busy;
        _slots.MouseFilter = busy ? MouseFilterEnum.Ignore : MouseFilterEnum.Stop;
        _slotInput.Editable = !busy;
        _lookup.Disabled = busy;
        _newGame.Disabled = busy;
        UpdateDetails();
    }

    private SlotChoice? FindChoice(string? slotId)
        => slotId is null
            ? null
            : _choices.FirstOrDefault(choice =>
                string.Equals(choice.Slot.Value, slotId, StringComparison.Ordinal));

    private void FillSlots(string? preferred)
    {
        var selected = preferred ?? SelectedSlotId;
        _slots.Clear();
        foreach (var choice in _choices)
        {
            var count = choice.Saves.Count;
            var text = choice.Error is null
                ? $"{choice.Slot.Value}  -  {count} sauvegarde(s)"
                : $"{choice.Slot.Value}  -  illisible ({choice.Error})";
            var at = _slots.AddItem(text);
            _slots.SetItemMetadata(at, choice.Slot.Value);
            _slots.SetItemTooltip(at, choice.Error ?? DescribeLatest(choice));
        }

        if (_choices.Count == 0)
        {
            // Clear() has already deselected every row. ItemList.Select(-1)
            // is not a valid Godot API call and would log a runtime error.
            UpdateDetails();
            return;
        }

        var index = _choices.FindIndex(choice => choice.Slot.Value == selected);
        _slots.Select(index >= 0 ? index : 0);
        UpdateDetails();
    }

    private void UpdateDetails()
    {
        var choice = FindChoice(SelectedSlotId);
        if (choice is null)
        {
            _details.Text = "Aucun slot sélectionné.";
            _resume.Disabled = true;
            return;
        }

        _details.Text = choice.Error is null
            ? DescribeLatest(choice)
            : $"Lecture impossible : {choice.Error}";
        _resume.Disabled = _busy || choice.Error is not null || choice.Saves.Count == 0;
    }

    private static string DescribeLatest(SlotChoice choice)
    {
        if (choice.Saves.Count == 0)
            return "Aucune sauvegarde dans ce slot.";
        var latest = choice.Saves[0];
        return $"{latest.Kind} - {latest.SavedAtUtc.ToLocalTime():dd/MM/yyyy HH:mm}"
            + $" - session {latest.SessionId.Value:D} - tick {latest.SimulationInstant.Ticks}";
    }
}
