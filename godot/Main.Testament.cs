using Godot;
using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using CoreError = Libert.Core.Results.Error;

namespace Libert.Host;

/// <summary>Player-facing testament workflow. The view collects a draft and
/// the character module writes and validates the persistent plan.</summary>
public partial class Main
{
    private TestamentPanel? _testamentPanel;
    private bool _testamentWasDown;
    private bool _testamentTest;
    private bool _testamentTestStarted;

    private TestamentPanel EnsureTestamentPanel()
    {
        if (_testamentPanel is not null)
            return _testamentPanel;

        var panel = new TestamentPanel();
        panel.SaveRequested += OnTestamentSaveRequested;
        panel.Closed += () => panel.Hide();
        _testamentPanel = panel;
        AddChild(panel);
        return panel;
    }

    private void PollTestamentKey()
    {
        var down = Input.IsPhysicalKeyPressed(Key.T)
            && GetViewport().GuiGetFocusOwner() is not LineEdit;
        if (down && !_testamentWasDown)
            ToggleTestament();
        _testamentWasDown = down;
    }

    private void ToggleTestament()
    {
        if (_store is null || _session is null)
        {
            SetNotice("Le testament n’est pas disponible avant le démarrage du monde.");
            return;
        }

        var panel = EnsureTestamentPanel();
        if (panel.Visible)
        {
            panel.Hide();
            return;
        }

        var refreshed = RefreshTestamentPanel();
        panel.Show();
        if (refreshed)
            panel.SetStatus("Choisissez le patrimoine familial par défaut ou des bénéficiaires personnalisés.");
        Log("testament : panneau ouvert");
    }

    private bool RefreshTestamentPanel()
    {
        var panel = EnsureTestamentPanel();
        if (_store is null || _session is null)
        {
            panel.SetStatus("Le monde ou la session n’est pas disponible.");
            return false;
        }

        var current = InheritancePlans.Get(_store, _habitant);
        if (current.IsFailure)
        {
            panel.SetStatus($"Testament illisible ({current.Error?.Code}) : "
                + $"{current.Error?.Message ?? "lecture refusée"}");
            return false;
        }

        panel.SetPlan(ReadTestamentCandidates(current.Value), current.Value);
        return true;
    }

    /// <summary>Lists persistent characters and families, not just the currently
    /// visible NPC squares. Existing recipients are retained even when their row
    /// can no longer be read, so refreshing never silently drops them.</summary>
    private List<TestamentPanel.Candidate> ReadTestamentCandidates(InheritancePlan? plan)
    {
        var store = RequireStore();
        var candidates = new List<TestamentPanel.Candidate>();
        var seen = new HashSet<EntityId>();

        foreach (var id in store.With<CharacterIdentity>())
        {
            if (id == _habitant || !seen.Add(id))
                continue;
            var identity = store.Get<CharacterIdentity>(id);
            var name = identity.IsSuccess
                ? identity.Value.Name
                : id.Value.ToString("D");
            candidates.Add(new TestamentPanel.Candidate(
                id, $"{name} ({ShortTestamentId(id)})"));
        }

        // A family is a valid beneficiary too, not just a fallback destination.
        // Keep it in the same ordered candidate list so its weight can be edited
        // exactly like a person's weight.
        foreach (var id in store.With<Family>())
        {
            if (!seen.Add(id))
                continue;
            var family = store.Get<Family>(id);
            var name = family.IsSuccess
                ? $"Famille — {family.Value.Name}"
                : "Famille illisible";
            candidates.Add(new TestamentPanel.Candidate(
                id, $"{name} ({ShortTestamentId(id)})"));
        }

        if (plan is not null)
        {
            foreach (var beneficiary in plan.Beneficiaries)
            {
                if (!seen.Add(beneficiary.Recipient))
                    continue;
                var reason = beneficiary.Recipient == _habitant
                    ? "propriétaire"
                    : "personnage ou famille introuvable";
                candidates.Add(new TestamentPanel.Candidate(
                    beneficiary.Recipient,
                    $"{beneficiary.Recipient.Value:D} ({reason})"));
            }
        }

        return candidates
            .OrderBy(candidate => candidate.Name, StringComparer.Ordinal)
            .ThenBy(candidate => candidate.Id.Value.ToString("D"), StringComparer.Ordinal)
            .ToList();
    }

    private static string ShortTestamentId(EntityId id)
        => id.Value.ToString("D")[..8];

    private void OnTestamentSaveRequested(TestamentPanel.Draft draft)
    {
        var panel = EnsureTestamentPanel();
        if (_store is null || _session is null)
        {
            panel.SetStatus("Le testament ne peut pas être écrit sans monde et session.");
            return;
        }
        if (draft.Beneficiaries is null)
        {
            panel.SetStatus("Testament refusé : la liste des bénéficiaires est absente.");
            return;
        }

        CoreError? failure = null;
        if (draft.UseFamilyPatrimony)
        {
            var cleared = InheritancePlans.Clear(_store, _habitant);
            if (cleared.IsFailure)
                failure = cleared.Error;
        }
        else if (draft.Mode == InheritanceDistributionMode.Equal)
        {
            var saved = InheritancePlans.SetEqual(_store, _habitant,
                draft.Beneficiaries.Select(beneficiary => beneficiary.Recipient).ToArray(),
                _session.Clock.CurrentInstant);
            if (saved.IsFailure)
                failure = saved.Error;
        }
        else if (draft.Mode == InheritanceDistributionMode.Weighted)
        {
            var saved = InheritancePlans.SetWeighted(_store, _habitant,
                draft.Beneficiaries.ToArray(), _session.Clock.CurrentInstant);
            if (saved.IsFailure)
                failure = saved.Error;
        }
        else
        {
            panel.SetStatus("Testament refusé : mode de répartition inconnu.");
            return;
        }

        if (failure is not null)
        {
            panel.SetStatus($"Testament refusé ({failure.Code}) : "
                + $"{failure.Message ?? "aucune modification"}");
            Log($"testament : refus {failure.Code} - {failure.Message}");
            return;
        }

        // Re-read the component after the write. A successful write followed by
        // a failed read is reported as such, never as a fully verified save.
        if (!RefreshTestamentPanel())
        {
            Log("testament : écriture effectuée mais relecture impossible");
            return;
        }

        var message = draft.UseFamilyPatrimony
            ? "Patrimoine familial par défaut rétabli."
            : draft.Mode == InheritanceDistributionMode.Equal
                ? $"Testament enregistré : parts égales pour {draft.Beneficiaries.Count} bénéficiaire(s)."
                : $"Testament enregistré : parts pondérées pour {draft.Beneficiaries.Count} bénéficiaire(s).";
        panel.SetStatus(message);
        SetNotice(message);
        Log($"testament : {message}");
    }
}
