using Godot;
using Libert.Core.Identity;
using Libert.Simulation.Sessions;

namespace Libert.Host;

/// <summary>
/// Player-facing choice of one of the worlds kept in memory by the host.
/// The panel presents metadata and emits intent; activation and save routing
/// stay in <see cref="WorldCoordinator"/> and the host composition.
/// </summary>
public partial class WorldSelectionPanel : PanelContainer
{
    /// <summary>One registered world as it should be read by the player.</summary>
    public sealed record WorldChoice(
        SessionId Id,
        string SaveSlot,
        SessionState State,
        bool IsCurrent);

    public event Action<SessionId>? SwitchRequested;
    public event Action? NewWorldRequested;
    public event Action? Closed;

    private readonly ItemList _worlds = new();
    private readonly Label _details = new();
    private readonly Label _status = new();
    private readonly Button _switch = new();
    private readonly Button _newWorld = new();
    private readonly Button _close = new();
    private readonly List<WorldChoice> _choices = [];
    private bool _busy;

    public WorldSelectionPanel()
    {
        AnchorRight = 1f;
        AnchorBottom = 1f;
        OffsetLeft = 180f;
        OffsetRight = -180f;
        OffsetTop = 64f;
        OffsetBottom = -64f;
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

        var title = new Label { Text = "Monde actif" };
        title.AddThemeFontSizeOverride("font_size", 24);
        column.AddChild(title);

        var subtitle = new Label
        {
            Text = "Choisissez un monde en mémoire ou créez-en un nouveau. "
                + "Le changement ne sauvegarde rien implicitement.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        subtitle.AddThemeFontSizeOverride("font_size", 13);
        column.AddChild(subtitle);

        _worlds.CustomMinimumSize = new Vector2(0, 170);
        _worlds.SizeFlagsVertical = SizeFlags.ExpandFill;
        _worlds.ItemSelected += _ => UpdateDetails();
        column.AddChild(_worlds);

        _details.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _details.CustomMinimumSize = new Vector2(0, 54);
        _details.AddThemeFontSizeOverride("font_size", 13);
        column.AddChild(_details);

        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _status.AddThemeFontSizeOverride("font_size", 13);
        _status.AddThemeColorOverride("font_color", new Color(0.80f, 0.85f, 0.92f));
        column.AddChild(_status);

        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", 8);
        _switch.Text = "Changer de monde";
        _switch.Pressed += () => RequestSelectedWorld();
        actions.AddChild(_switch);
        _newWorld.Text = "Nouveau monde";
        _newWorld.Pressed += RequestNewWorld;
        actions.AddChild(_newWorld);
        _close.Text = "Fermer";
        _close.Pressed += RequestClose;
        actions.AddChild(_close);
        column.AddChild(actions);

        SetStatus("Choisissez un monde, créez-en un nouveau, ou fermez ce panneau.");
        UpdateDetails();
    }

    public int WorldCount => _choices.Count;
    public string StatusText => _status.Text;
    public bool Busy => _busy;

    public SessionId? SelectedWorldId
    {
        get
        {
            var selected = _worlds.GetSelectedItems();
            if (selected.Length == 0 || selected[0] < 0
                || selected[0] >= _worlds.ItemCount)
                return null;
            var raw = _worlds.GetItemMetadata(selected[0]).AsString();
            return Guid.TryParse(raw, out var id) ? new SessionId(id) : null;
        }
    }

    /// <summary>Replaces the visible worlds while preserving the selection when possible.</summary>
    public void SetWorlds(IReadOnlyList<WorldChoice> choices)
    {
        ArgumentNullException.ThrowIfNull(choices);
        var selected = SelectedWorldId;
        _choices.Clear();
        foreach (var choice in choices)
            _choices.Add(choice);
        FillWorlds(selected);
    }

    /// <summary>Selects exactly one registered world without guessing.</summary>
    public bool SelectWorld(SessionId id)
    {
        for (var index = 0; index < _worlds.ItemCount; index++)
        {
            var raw = _worlds.GetItemMetadata(index).AsString();
            if (!Guid.TryParse(raw, out var candidate) || candidate != id.Value)
                continue;
            _worlds.Select(index);
            UpdateDetails();
            return true;
        }

        SetStatus($"Le monde '{id.Value:D}' n’est pas dans la liste.");
        return false;
    }

    public bool RequestSelectedWorld()
    {
        if (_busy)
            return false;
        var id = SelectedWorldId;
        if (id is null || FindChoice(id.Value) is null)
        {
            SetStatus("Sélectionnez un monde enregistré.");
            return false;
        }

        SwitchRequested?.Invoke(id.Value);
        return true;
    }

    public void RequestNewWorld()
    {
        if (!_busy)
            NewWorldRequested?.Invoke();
    }

    public void RequestClose()
    {
        if (!_busy)
            Closed?.Invoke();
    }

    public void SetStatus(string text) => _status.Text = text;

    public void SetBusy(bool busy)
    {
        _busy = busy;
        _worlds.MouseFilter = busy ? MouseFilterEnum.Ignore : MouseFilterEnum.Stop;
        _switch.Disabled = busy;
        _newWorld.Disabled = busy;
        _close.Disabled = busy;
        UpdateDetails();
    }

    private WorldChoice? FindChoice(SessionId id)
        => _choices.FirstOrDefault(choice => choice.Id == id);

    private void FillWorlds(SessionId? preferred)
    {
        var selected = preferred ?? SelectedWorldId;
        _worlds.Clear();
        foreach (var choice in _choices)
        {
            var current = choice.IsCurrent ? "courant" : "en veille";
            var at = _worlds.AddItem(
                $"{choice.Id.Value:D} — {current} — {choice.State} — {choice.SaveSlot}");
            _worlds.SetItemMetadata(at, choice.Id.Value.ToString("D"));
            _worlds.SetItemTooltip(at,
                $"Session {choice.Id.Value:D} — slot {choice.SaveSlot}");
        }

        if (_choices.Count == 0)
        {
            UpdateDetails();
            return;
        }

        var index = selected is { } id
            ? _choices.FindIndex(choice => choice.Id == id)
            : -1;
        _worlds.Select(index >= 0 ? index : 0);
        UpdateDetails();
    }

    private void UpdateDetails()
    {
        var id = SelectedWorldId;
        var choice = id is { } value ? FindChoice(value) : null;
        if (choice is null)
        {
            _details.Text = _choices.Count == 0
                ? "Aucun monde enregistré. Créez un nouveau monde."
                : "Aucun monde sélectionné.";
            _switch.Disabled = true;
            return;
        }

        _details.Text = $"Session {choice.Id.Value:D}\n"
            + $"Slot de sauvegarde : {choice.SaveSlot}\n"
            + $"État : {choice.State} — {(choice.IsCurrent ? "monde courant" : "monde en veille")}";
        _switch.Disabled = _busy;
    }
}
