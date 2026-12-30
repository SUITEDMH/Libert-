using Godot;
using Libert.Persistence.Snapshots;

namespace Libert.Host;

/// <summary>Small player-facing dialog used when F5 asks for a save name.</summary>
public partial class SaveNamePanel : PanelContainer
{
    public event Action<string>? Submitted;
    public event Action? Cancelled;

    private readonly Label _title = new();
    private readonly Label _status = new();
    private readonly LineEdit _input = new();
    private readonly Button _confirm = new();
    private readonly Button _cancel = new();
    private bool _busy;

    public SaveNamePanel()
    {
        AnchorRight = 1f;
        AnchorBottom = 1f;
        OffsetLeft = 300f;
        OffsetRight = -300f;
        OffsetTop = 220f;
        OffsetBottom = -220f;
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

        _title.Text = "Nom de la sauvegarde";
        _title.AddThemeFontSizeOverride("font_size", 22);
        column.AddChild(_title);

        var explanation = new Label
        {
            Text = "Le nom est un libellé personnel, non une identité unique. 64 caractères maximum.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        explanation.AddThemeFontSizeOverride("font_size", 13);
        column.AddChild(explanation);

        _input.MaxLength = SaveName.MaxLength;
        _input.PlaceholderText = "Nom de la sauvegarde";
        _input.TextSubmitted += _ => RequestSubmit();
        column.AddChild(_input);

        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _status.AddThemeFontSizeOverride("font_size", 13);
        column.AddChild(_status);

        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", 8);
        _confirm.Text = "Enregistrer";
        _confirm.Pressed += () => RequestSubmit();
        actions.AddChild(_confirm);
        _cancel.Text = "Annuler";
        _cancel.Pressed += () =>
        {
            if (!_busy)
                Cancelled?.Invoke();
        };
        actions.AddChild(_cancel);
        column.AddChild(actions);

        SetStatus("Choisissez un nom, ou annulez pour ne rien enregistrer.");
    }

    public string StatusText => _status.Text;
    public string NameText => _input.Text;

    public void SetSaveName(string? value) => _input.Text = value ?? string.Empty;

    public void Open(string? initialName = null)
    {
        _input.Text = initialName ?? string.Empty;
        SetStatus("Choisissez un nom, ou annulez pour ne rien enregistrer.");
        Show();
        _input.GrabFocus();
        _input.SelectAll();
    }

    public bool RequestSubmit()
    {
        if (_busy)
            return false;
        if (!SaveName.TryParse(_input.Text, out var name))
        {
            SetStatus("Nom invalide : utilisez un texte non vide de 64 caractères maximum, sans caractère de contrôle.");
            return false;
        }

        Submitted?.Invoke(name.Value);
        return true;
    }

    public void SetBusy(bool busy)
    {
        _busy = busy;
        _input.Editable = !busy;
        _confirm.Disabled = busy;
        _cancel.Disabled = busy;
    }

    public void SetStatus(string text) => _status.Text = text;
}
