using Godot;
using Libert.Composition;
using Libert.Content;
using Libert.Persistence.Snapshots;

namespace Libert.Host;

/// <summary>
/// Player-facing slot selection at startup. The host knows the two workflow slots;
/// another id can be entered explicitly. No persistence API is added here: every
/// read goes through the existing store and SessionResume.
/// </summary>
public partial class Main
{
    private static readonly string[] SlotSelectionKnownSlotIds = ["default", "checkpoint"];

    private readonly Dictionary<string, SlotSelectionPanel.SlotChoice> _slotChoices =
        new(StringComparer.Ordinal);
    private SlotSelectionPanel? _slotPanel;
    private TaskCompletionSource<SlotSelectionRequest>? _slotSelectionSource;
    private SaveSlotId _resumeSlot = SaveSlotId.Default;
    private bool _slotsTest;
    private bool _slotsTestStarted;
    private bool _skipSlotSelection;

    private readonly record struct SlotSelectionRequest(SaveSlotId? Slot, bool NewGame);

    /// <summary>
    /// Keeps the historical non-interactive path unchanged. A windowed game asks
    /// before opening a session; headless hooks never wait for a click.
    /// </summary>
    private async Task SelectResumeAsync()
    {
        if (_saves is null || _skipSlotSelection || _newGame || _noSaves
            || string.Equals(DisplayServer.GetName(), "headless",
                StringComparison.OrdinalIgnoreCase))
        {
            await DecideResumeAsync();
            return;
        }

        await ChooseResumeSlotAsync();
    }

    private async Task ChooseResumeSlotAsync()
    {
        if (_saves is null)
            return;

        Log("reprise : préparation du choix des slots");
        var panel = EnsureSlotPanel();
        Log("reprise : panneau de slots créé");
        await RefreshSlotChoicesAsync();
        Log("reprise : métadonnées des slots lues");
        panel.SetBusy(false);
        panel.Show();
        Log("reprise : panneau de slots affiché");

        while (true)
        {
            var source = new TaskCompletionSource<SlotSelectionRequest>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            _slotSelectionSource = source;
            var request = await source.Task;
            _slotSelectionSource = null;

            if (request.NewGame)
            {
                _newGame = true;
                _resumeSlot = SaveSlotId.Default;
                _resume = new ResumeDecision(ResumeOutcome.Fresh, null, null, null);
                panel.Hide();
                Log("reprise : nouvelle partie demandée dans le choix des slots");
                return;
            }

            if (request.Slot is not { } slot)
            {
                panel.SetStatus("Choisissez un slot valide ou demandez une nouvelle partie.");
                continue;
            }

            panel.SetBusy(true);
            ResumeDecision decision;
            try
            {
                decision = await SessionResume.DecideAsync(
                    _saves, slot, _catalog?.DefinitionVersions,
                    expectedUniverseContext: EraId,
                    allowLegacyUniverseContext: _eraName == ContentEraCatalog.DefaultName);
            }
            catch (Exception exception)
            {
                panel.SetBusy(false);
                panel.SetStatus($"Lecture du slot impossible : {exception.Message}");
                Log($"reprise : exception pendant la lecture du slot '{slot.Value}' : {exception.Message}");
                continue;
            }

            if (decision.Outcome == ResumeOutcome.Resumable && decision.Capture is not null)
            {
                _resume = decision;
                _resumeSlot = slot;
                panel.Hide();
                Log($"reprise : slot '{slot.Value}' sélectionné, "
                    + $"sauvegarde du {Describe(decision)}");
                return;
            }

            _resume = decision;
            _resumeSlot = slot;
            panel.SetBusy(false);
            if (decision.Outcome == ResumeOutcome.Resumable)
            {
                panel.SetStatus($"Reprise refusée pour le slot '{slot.Value}' : capture absente. "
                    + "Choisissez un autre slot ou une nouvelle partie.");
                Log($"reprise : capture absente malgré une décision Resumable pour '{slot.Value}'");
                continue;
            }
            var reason = decision.Reason?.Code ?? decision.Outcome.ToString();
            var message = decision.Outcome == ResumeOutcome.Fresh
                ? $"Le slot '{slot.Value}' ne contient aucune sauvegarde."
                : $"Reprise refusée pour le slot '{slot.Value}' ({reason}) : "
                    + $"{decision.Reason?.Message ?? "aucune sauvegarde utilisable"}.";
            panel.SetStatus(message + " Choisissez un autre slot ou une nouvelle partie.");
            Log($"reprise : {message}");
        }
    }

    private SlotSelectionPanel EnsureSlotPanel()
    {
        if (_slotPanel is not null)
            return _slotPanel;

        var panel = new SlotSelectionPanel();
        panel.ResumeRequested += OnSlotResumeRequested;
        panel.NewGameRequested += OnSlotNewGameRequested;
        panel.LookupRequested += OnSlotLookupRequested;
        _slotPanel = panel;
        AddChild(panel);
        return panel;
    }

    private void OnSlotResumeRequested(string slotId)
    {
        if (!SaveSlotId.TryParse(slotId, out var slot))
        {
            _slotPanel?.SetStatus("Identifiant de slot invalide.");
            return;
        }
        _slotSelectionSource?.TrySetResult(new SlotSelectionRequest(slot, NewGame: false));
    }

    private void OnSlotNewGameRequested()
        => _slotSelectionSource?.TrySetResult(new SlotSelectionRequest(null, NewGame: true));

    private void OnSlotLookupRequested(string slotId)
    {
        if (!SaveSlotId.TryParse(slotId, out var slot))
        {
            _slotPanel?.SetStatus("Identifiant de slot invalide.");
            return;
        }
        _ = LookupSlotAsync(slot);
    }

    private async Task RefreshSlotChoicesAsync()
    {
        _slotChoices.Clear();
        foreach (var id in SlotSelectionKnownSlotIds)
        {
            if (!SaveSlotId.TryParse(id, out var slot))
                continue;
            Log($"reprise : lecture des métadonnées du slot '{slot.Value}'");
            _slotChoices[slot.Value] = await ReadSlotChoiceAsync(slot);
            Log($"reprise : métadonnées du slot '{slot.Value}' lues");
        }
        EnsureSlotPanel().SetChoices(_slotChoices.Values.ToArray());
        Log("reprise : choix des slots remplis");
    }

    private async Task LookupSlotAsync(SaveSlotId slot)
    {
        var panel = EnsureSlotPanel();
        if (_saves is null)
        {
            panel.SetStatus("Les sauvegardes sont désactivées pour cette exécution.");
            return;
        }

        panel.SetBusy(true);
        try
        {
            var choice = await ReadSlotChoiceAsync(slot);
            _slotChoices[slot.Value] = choice;
            panel.AddOrUpdateChoice(choice);
            panel.SelectSlot(slot.Value);
            panel.SetStatus(choice.Error is null
                ? $"Slot '{slot.Value}' lu : {choice.Saves.Count} sauvegarde(s)."
                : $"Slot '{slot.Value}' illisible : {choice.Error}");
        }
        catch (Exception exception)
        {
            panel.SetStatus($"Lecture du slot impossible : {exception.Message}");
            Log($"reprise : exception pendant la recherche du slot '{slot.Value}' : {exception.Message}");
        }
        finally
        {
            panel.SetBusy(false);
        }
    }

    private async Task<SlotSelectionPanel.SlotChoice> ReadSlotChoiceAsync(SaveSlotId slot)
    {
        if (_saves is null)
            return new SlotSelectionPanel.SlotChoice(slot, [], "sauvegardes désactivées");

        try
        {
            var listed = await _saves.ListAsync(null, slot);
            return listed.IsSuccess
                ? new SlotSelectionPanel.SlotChoice(slot, listed.Value)
                : new SlotSelectionPanel.SlotChoice(
                    slot, [], listed.Error?.Code ?? "liste illisible");
        }
        catch (Exception exception)
        {
            return new SlotSelectionPanel.SlotChoice(
                slot, [], $"lecture impossible ({exception.Message})");
        }
    }
}
