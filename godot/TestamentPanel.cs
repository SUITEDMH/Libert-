using System.Globalization;
using Godot;
using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;

namespace Libert.Host;

/// <summary>
/// Player-facing testament editor. The panel collects an intent; the host writes
/// it through <see cref="InheritancePlans"/>, which remains the only authority
/// for validation and persistence in the entity store.
/// </summary>
public partial class TestamentPanel : PanelContainer
{
    /// <summary>One character that can be chosen as a beneficiary.</summary>
    public sealed record Candidate(EntityId Id, string Name);

    /// <summary>The complete choice made in the panel. The family default is
    /// represented by the absence of a custom plan, not by a hidden beneficiary.</summary>
    public sealed record Draft(
        bool UseFamilyPatrimony,
        InheritanceDistributionMode Mode,
        IReadOnlyList<InheritanceBeneficiary> Beneficiaries);

    public event Action<Draft>? SaveRequested;
    public event Action? Closed;

    private sealed class Row
    {
        public Row(Candidate candidate, CheckBox choice, LineEdit weight)
        {
            Candidate = candidate;
            Choice = choice;
            Weight = weight;
        }

        public Candidate Candidate { get; }
        public CheckBox Choice { get; }
        public LineEdit Weight { get; }
    }

    private readonly VBoxContainer _candidateRows = new();
    private readonly CheckBox _familyDefault = new();
    private readonly OptionButton _mode = new();
    private readonly Label _summary = new();
    private readonly Label _status = new();
    private readonly Button _save = new();
    private readonly Button _close = new();
    private readonly List<Row> _rows = [];
    private bool _busy;

    public TestamentPanel()
    {
        AnchorRight = 1f;
        AnchorBottom = 1f;
        OffsetLeft = 170f;
        OffsetRight = -170f;
        OffsetTop = 56f;
        OffsetBottom = -56f;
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

        var title = new Label { Text = "Testament" };
        title.AddThemeFontSizeOverride("font_size", 24);
        column.AddChild(title);

        var subtitle = new Label
        {
            Text = "Sans testament personnalisé, le stock personnel rejoint le patrimoine familial. "
                + "Le testament peut aussi répartir des parts entre personnes et familles ; en mode pondéré, "
                + "chaque bénéficiaire a un poids positif et les restes suivent le plus grand reste dans l’ordre choisi. "
                + "Seuls les membres consultent le patrimoine familial et seul le Head le modifie ; le testament ne change pas ces droits.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        subtitle.AddThemeFontSizeOverride("font_size", 13);
        column.AddChild(subtitle);

        _familyDefault.Text = "Utiliser le patrimoine familial par défaut";
        _familyDefault.Toggled += _ => UpdateControls();
        column.AddChild(_familyDefault);

        var modeRow = new HBoxContainer();
        modeRow.AddThemeConstantOverride("separation", 8);
        var modeLabel = new Label { Text = "Répartition" };
        modeRow.AddChild(modeLabel);
        _mode.AddItem("Parts égales");
        _mode.AddItem("Parts pondérées");
        _mode.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _mode.ItemSelected += _ => UpdateControls();
        modeRow.AddChild(_mode);
        column.AddChild(modeRow);

        _summary.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _summary.CustomMinimumSize = new Vector2(0, 44);
        _summary.AddThemeFontSizeOverride("font_size", 13);
        _summary.AddThemeColorOverride("font_color", new Color(0.80f, 0.85f, 0.92f));
        column.AddChild(_summary);

        var beneficiariesLabel = new Label { Text = "Bénéficiaires (personnes ou familles)" };
        beneficiariesLabel.AddThemeFontSizeOverride("font_size", 15);
        column.AddChild(beneficiariesLabel);

        var scroll = new ScrollContainer
        {
            CustomMinimumSize = new Vector2(0, 170),
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        _candidateRows.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _candidateRows.AddThemeConstantOverride("separation", 5);
        scroll.AddChild(_candidateRows);
        column.AddChild(scroll);

        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _status.CustomMinimumSize = new Vector2(0, 42);
        _status.AddThemeFontSizeOverride("font_size", 13);
        _status.AddThemeColorOverride("font_color", new Color(0.80f, 0.85f, 0.92f));
        column.AddChild(_status);

        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", 8);
        _save.Text = "Enregistrer le testament";
        _save.Pressed += () => RequestSave();
        actions.AddChild(_save);
        _close.Text = "Fermer";
        _close.Pressed += RequestClose;
        actions.AddChild(_close);
        column.AddChild(actions);

        SetPlan([], null);
        SetStatus("Choisissez le patrimoine familial par défaut ou des bénéficiaires personnalisés.");
    }

    public int CandidateCount => _rows.Count;
    public string StatusText => _status.Text;
    public string SummaryText => _summary.Text;
    public bool UseFamilyPatrimony => _familyDefault.ButtonPressed;
    public bool Busy => _busy;

    public InheritanceDistributionMode SelectedMode => _mode.Selected == 1
        ? InheritanceDistributionMode.Weighted
        : InheritanceDistributionMode.Equal;

    public IReadOnlyList<EntityId> CandidateIds => _rows
        .Select(row => row.Candidate.Id)
        .ToArray();

    /// <summary>Replaces the editor with the plan currently stored by the engine.
    /// A null plan is the family-patrimony default.</summary>
    public void SetPlan(IReadOnlyList<Candidate> candidates, InheritancePlan? plan)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        _familyDefault.SetPressedNoSignal(plan is null);
        _mode.Select(plan?.Mode == InheritanceDistributionMode.Weighted ? 1 : 0);
        _summary.Text = DescribePlan(plan, candidates);
        RebuildRows(candidates, plan);
        UpdateControls();
    }

    public void SetFamilyDefault(bool value)
    {
        _familyDefault.SetPressedNoSignal(value);
        UpdateControls();
    }

    public void SetMode(InheritanceDistributionMode mode)
    {
        if (!Enum.IsDefined(mode))
            throw new ArgumentOutOfRangeException(nameof(mode));
        _mode.Select(mode == InheritanceDistributionMode.Weighted ? 1 : 0);
        UpdateControls();
    }

    public bool SetBeneficiarySelected(EntityId id, bool selected)
    {
        var row = FindRow(id);
        if (row is null)
            return false;
        row.Choice.SetPressedNoSignal(selected);
        UpdateControls();
        return true;
    }

    public bool SetBeneficiaryWeight(EntityId id, long weight)
    {
        var row = FindRow(id);
        if (row is null)
            return false;
        row.Weight.Text = weight.ToString(CultureInfo.InvariantCulture);
        return true;
    }

    /// <summary>Emits the draft only after the panel's own checks. The engine
    /// checks the characters again at the simulation instant of the write.</summary>
    public bool RequestSave()
    {
        if (_busy)
            return false;

        if (_familyDefault.ButtonPressed)
        {
            SaveRequested?.Invoke(new Draft(
                true, SelectedMode, Array.Empty<InheritanceBeneficiary>()));
            return true;
        }

        var beneficiaries = new List<InheritanceBeneficiary>();
        foreach (var row in _rows)
        {
            if (!row.Choice.ButtonPressed)
                continue;

            var weight = 1L;
            if (SelectedMode == InheritanceDistributionMode.Weighted
                && (!long.TryParse(row.Weight.Text, NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out weight) || weight < 1))
            {
                SetStatus($"Poids invalide pour {row.Candidate.Name} : "
                    + "utilisez un entier strictement positif.");
                return false;
            }

            beneficiaries.Add(new InheritanceBeneficiary(row.Candidate.Id, weight));
        }

        if (beneficiaries.Count == 0)
        {
            SetStatus("Sélectionnez au moins un bénéficiaire, ou gardez le patrimoine familial par défaut.");
            return false;
        }

        SaveRequested?.Invoke(new Draft(false, SelectedMode, beneficiaries));
        return true;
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
        UpdateControls();
    }

    private Row? FindRow(EntityId id)
        => _rows.FirstOrDefault(row => row.Candidate.Id == id);

    private void RebuildRows(
        IReadOnlyList<Candidate> candidates, InheritancePlan? plan)
    {
        foreach (var child in _candidateRows.GetChildren())
        {
            _candidateRows.RemoveChild(child);
            child.QueueFree();
        }
        _rows.Clear();

        var selected = new Dictionary<EntityId, long>();
        if (plan is not null)
        {
            foreach (var beneficiary in plan.Beneficiaries)
                selected[beneficiary.Recipient] = beneficiary.Weight;
        }

        foreach (var candidate in candidates)
        {
            var choice = new CheckBox
            {
                Text = candidate.Name,
                ButtonPressed = selected.TryGetValue(candidate.Id, out _)
            };
            choice.Toggled += _ => UpdateControls();

            var weight = new LineEdit
            {
                Text = selected.TryGetValue(candidate.Id, out var savedWeight)
                    ? savedWeight.ToString(CultureInfo.InvariantCulture)
                    : string.Empty,
                PlaceholderText = "poids",
                CustomMinimumSize = new Vector2(92, 0),
                TooltipText = "Entier strictement positif en mode pondéré"
            };

            var line = new HBoxContainer();
            line.AddThemeConstantOverride("separation", 8);
            choice.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            line.AddChild(choice);
            line.AddChild(new Label { Text = "Poids" });
            line.AddChild(weight);
            _candidateRows.AddChild(line);
            _rows.Add(new Row(candidate, choice, weight));
        }
    }

    private void UpdateControls()
    {
        var family = _familyDefault.ButtonPressed;
        var weighted = SelectedMode == InheritanceDistributionMode.Weighted;
        _familyDefault.Disabled = _busy;
        _mode.Disabled = _busy || family;
        _save.Disabled = _busy;
        _close.Disabled = _busy;

        foreach (var row in _rows)
        {
            row.Choice.Disabled = _busy || family;
            row.Weight.Editable = !_busy && !family && weighted
                && row.Choice.ButtonPressed;
        }
    }

    private static string DescribePlan(
        InheritancePlan? plan, IReadOnlyList<Candidate> candidates)
    {
        if (plan is null)
            return "Patrimoine familial par défaut : aucun testament personnalisé.";

        var names = candidates.ToDictionary(candidate => candidate.Id, candidate => candidate.Name);
        var parts = new List<string>();
        foreach (var beneficiary in plan.Beneficiaries)
        {
            var name = names.TryGetValue(beneficiary.Recipient, out var candidateName)
                ? candidateName
                : beneficiary.Recipient.Value.ToString("D");
            parts.Add(plan.Mode == InheritanceDistributionMode.Weighted
                ? $"{name} (poids {beneficiary.Weight.ToString(CultureInfo.InvariantCulture)})"
                : name);
        }

        var mode = plan.Mode == InheritanceDistributionMode.Weighted
            ? "parts pondérées"
            : "parts égales";
        return $"Testament actuel : {mode} — {string.Join(", ", parts)}";
    }
}
