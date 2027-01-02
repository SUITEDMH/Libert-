using Godot;
using Libert.Content;
using Libert.Core.Identity;

namespace Libert.Host;

/// <summary>
/// Small, keyboard-friendly catalogue of the validated J06 gestures. The panel
/// only displays content and emits requests; the engine remains the owner of
/// target validation and execution.
/// </summary>
public sealed partial class J06ActivityPanel : PanelContainer
{
    private readonly ItemList _activities = new();
    private readonly Label _details = new();
    private readonly Label _status = new();
    private readonly Button _assignCollector = new() { Text = "Devenir cueilleur polyvalent" };
    private readonly List<ContentId> _ids = [];
    private readonly List<ContentEntry> _entries = [];
    private int _selectedIndex = -1;

    public J06ActivityPanel()
    {
        AnchorLeft = 1f;
        AnchorRight = 1f;
        OffsetLeft = -520f;
        OffsetRight = -16f;
        OffsetTop = 96f;
        OffsetBottom = -16f;
        GrowHorizontal = GrowDirection.End;

        AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.07f, 0.08f, 0.10f, 0.97f),
            BorderColor = new Color(0.35f, 0.45f, 0.60f, 0.9f),
            BorderWidthLeft = 2,
            BorderWidthTop = 2,
            BorderWidthRight = 2,
            BorderWidthBottom = 2,
            ContentMarginLeft = 14f,
            ContentMarginRight = 14f,
            ContentMarginTop = 12f,
            ContentMarginBottom = 12f
        });

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 8);
        AddChild(column);

        var title = new Label
        {
            Text = "Gestes J06 — extraction et collecte"
        };
        // Set the font through the theme API; keeping the title in the panel
        // makes the entry point discoverable without reading the content file.
        title.AddThemeFontSizeOverride("font_size", 20);
        column.AddChild(title);

        var hint = new Label
        {
            Text = "J : fermer — flèches : choisir — Entrée : exécuter — Échap : fermer",
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        hint.AddThemeFontSizeOverride("font_size", 12);
        column.AddChild(hint);

        _activities.CustomMinimumSize = new Vector2(0, 300);
        _activities.SizeFlagsVertical = SizeFlags.ExpandFill;
        _activities.ItemSelected += index =>
        {
            _selectedIndex = checked((int)index);
            UpdateDetails();
        };
        column.AddChild(_activities);

        _details.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _details.AddThemeFontSizeOverride("font_size", 12);
        column.AddChild(_details);

        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", 8);
        var execute = new Button { Text = "Exécuter le geste" };
        execute.Pressed += () => ExecuteRequested?.Invoke();
        buttons.AddChild(execute);
        _assignCollector.Pressed += () => CollectorAssignmentRequested?.Invoke();
        buttons.AddChild(_assignCollector);
        var close = new Button { Text = "Fermer" };
        close.Pressed += () =>
        {
            Hide();
            Closed?.Invoke();
        };
        buttons.AddChild(close);
        column.AddChild(buttons);

        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _status.AddThemeFontSizeOverride("font_size", 12);
        column.AddChild(_status);

        Hide();
    }

    public event Action? ExecuteRequested;
    public event Action? CollectorAssignmentRequested;
    public event Action? Closed;

    public int ActivityCount => _ids.Count;
    public string? SelectedActivityId => _selectedIndex >= 0
        && _selectedIndex < _ids.Count
        ? _ids[_selectedIndex].Value
        : null;

    public void SetCollectorAssignmentAvailable(bool available)
        => _assignCollector.Visible = available;

    public void SetActivities(IReadOnlyList<ContentEntry> entries)
    {
        _ids.Clear();
        _entries.Clear();
        _activities.Clear();
        foreach (var entry in entries)
        {
            _entries.Add(entry);
            var label = entry.Parameter("label");
            var name = label.IsSuccess
                ? label.Value.AsText("label").Value
                : ContentVocabulary.EntryName(entry.Id.Value);
            _ids.Add(entry.Id);
            _activities.AddItem($"{entry.Id.Value} — {name}");
        }
        _selectedIndex = -1;
        if (_ids.Count > 0)
            SelectIndex(0);
        UpdateDetails();
    }

    public void SelectActivity(string id)
    {
        var index = _ids.FindIndex(candidate => candidate.Value == id);
        if (index >= 0)
            SelectIndex(index);
        UpdateDetails();
    }

    public void SelectRelative(int delta)
    {
        if (_ids.Count == 0)
            return;
        var selected = _selectedIndex < 0 ? 0 : _selectedIndex;
        var next = Math.Clamp(selected + delta, 0, _ids.Count - 1);
        SelectIndex(next);
        UpdateDetails();
    }

    private void SelectIndex(int index)
    {
        _selectedIndex = index;
        _activities.Select(index);
    }

    public void SetStatus(string text) => _status.Text = text;

    private void UpdateDetails()
    {
        if (_selectedIndex < 0 || _selectedIndex >= _entries.Count)
        {
            _details.Text = _ids.Count == 0
                ? "Aucune activité J06 dans le catalogue actif."
                : "Sélectionnez un geste.";
            return;
        }

        var entry = _entries[_selectedIndex];
        var action = TextParameter(entry, "action");
        var mode = TextParameter(entry, "mode");
        _details.Text = action == "transport" && mode == "deliver_stock"
            ? "Cible : la zone de destination. Le stock du joueur est transféré\n"
                + "sans changer ses quantités ; le joueur doit être sur place."
            : action == "transport"
                ? "Cible : un objet compatible. Portez-le jusqu’à la destination,\n"
                    + "puis exécutez à nouveau pour le déporter sans changer sa quantité."
                : action is "sort" or "trier_par_etat"
                    ? "Cible : aucune. Le tri porte sur les lignes du stock\n"
                        + "et ne change aucune quantité."
                    : "Cible : le gisement ou l’objet le plus proche correspondant.\n"
                        + "La validation et le résultat restent ceux du moteur.";
    }

    private static string? TextParameter(ContentEntry entry, string name)
        => entry.Parameters.TryGetValue(name, out var parameter) ? parameter.Text : null;
}
