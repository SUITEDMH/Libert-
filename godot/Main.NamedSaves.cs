using Godot;
using Libert.Persistence.Snapshots;

namespace Libert.Host;

/// <summary>Player-facing named saves: F5 names a manual save and F7 renames history entries.</summary>
public partial class Main
{
    private SaveNamePanel? _saveNamePanel;
    private SaveHistoryPanel? _saveHistoryPanel;
    private bool _historyWasDown;
    private bool _historyLoading;
    private bool _renamePending;
    private Task? _manualSaveOperation;
    private Task? _historyRenameOperation;

    private void PollSaveHistoryKey()
    {
        var historyDown = Input.IsPhysicalKeyPressed(Key.F7)
            && GetViewport().GuiGetFocusOwner() is not LineEdit;
        if (historyDown && !_historyWasDown && _saveNamePanel?.Visible != true)
            ToggleSaveHistory();
        _historyWasDown = historyDown;
    }

    private SaveNamePanel EnsureSaveNamePanel()
    {
        if (_saveNamePanel is not null)
            return _saveNamePanel;

        var panel = new SaveNamePanel();
        panel.Submitted += OnSaveNameSubmitted;
        panel.Cancelled += () => panel.Hide();
        _saveNamePanel = panel;
        AddChild(panel);
        return panel;
    }

    private void OnSaveNameSubmitted(string name)
    {
        var panel = EnsureSaveNamePanel();
        if (!SaveName.TryParse(name, out _))
        {
            panel.SetStatus("Nom invalide : aucune sauvegarde n’a été écrite.");
            return;
        }
        if (_session is not { } session)
        {
            panel.SetStatus("Pas de session : rien à sauvegarder.");
            return;
        }
        if (_saves is null || _sessionWriter is null)
        {
            panel.SetStatus("Sauvegardes désactivées : aucune écriture.");
            return;
        }
        if (_manualSavePending)
        {
            panel.SetStatus("Une sauvegarde est déjà en cours.");
            return;
        }

        panel.Hide();
        _manualSavePending = true;
        _manualSaveOperation = SaveManuallyAsync(session, name);
    }

    private SaveHistoryPanel EnsureSaveHistoryPanel()
    {
        if (_saveHistoryPanel is not null)
            return _saveHistoryPanel;

        var panel = new SaveHistoryPanel();
        panel.RenameRequested += OnHistoryRenameRequested;
        panel.Closed += () => panel.Hide();
        _saveHistoryPanel = panel;
        AddChild(panel);
        return panel;
    }

    private void ToggleSaveHistory()
    {
        var panel = EnsureSaveHistoryPanel();
        if (panel.Visible)
        {
            panel.Hide();
            return;
        }
        _ = OpenSaveHistoryAsync(panel);
    }

    private async Task OpenSaveHistoryAsync(SaveHistoryPanel panel)
    {
        if (_historyLoading)
            return;
        _historyLoading = true;
        panel.SetBusy(true);
        panel.Show();
        panel.SetStatus("Lecture de l’historique…");
        try
        {
            if (_saves is null)
            {
                panel.SetEntries([]);
                panel.SetStatus("Sauvegardes désactivées pour cette exécution.");
                return;
            }

            var entries = await ReadHistoryEntriesAsync();
            panel.SetEntries(entries);
            panel.SetStatus(entries.Length == 0
                ? "Aucune sauvegarde dans les slots connus de l’hôte."
                : $"{entries.Length} sauvegarde(s) lue(s). Choisissez une ligne puis un nouveau nom.");
        }
        catch (Exception exception)
        {
            panel.SetEntries([]);
            panel.SetStatus($"Historique illisible : {exception.Message}");
            Log($"historique : lecture impossible : {exception.Message}");
        }
        finally
        {
            _historyLoading = false;
            panel.SetBusy(false);
        }
    }

    private async Task<SnapshotInfo[]> ReadHistoryEntriesAsync()
    {
        if (_saves is null)
            throw new InvalidOperationException("les sauvegardes sont désactivées");

        var slotIds = SlotSelectionKnownSlotIds
            .Concat(_slotChoices.Keys)
            .Concat(_playerWorldsEnabled && _session is not null
                ? new[]
                {
                    WorldSaveSlot(_session.Id).Value,
                    WorldCheckpointSaveSlot(_session.Id).Value
                }
                : Array.Empty<string>())
            .Concat(_hostWorlds.Values.Select(entry => entry.SaveSlot.Value))
            .Concat(_hostWorlds.Values.Select(entry => entry.CheckpointSaveSlot.Value))
            .Distinct(StringComparer.Ordinal);
        var entries = new List<SnapshotInfo>();
        foreach (var id in slotIds)
        {
            if (!SaveSlotId.TryParse(id, out var slot))
                continue;
            var listed = await _saves.ListAsync(null, slot);
            if (listed.IsFailure)
                throw new InvalidOperationException(
                    $"slot '{slot.Value}' : {listed.Error?.Code ?? "lecture refusée"}");
            entries.AddRange(listed.Value);
        }

        return entries
            .OrderByDescending(entry => entry.SavedAtUtc)
            .ThenByDescending(entry => entry.SimulationInstant.Ticks)
            .ThenBy(entry => entry.Id.Value.ToString("D"), StringComparer.Ordinal)
            .ToArray();
    }

    private void OnHistoryRenameRequested(SnapshotInfo entry, string name)
        => _historyRenameOperation = RenameHistoryEntryAsync(entry, name);

    private async Task RenameHistoryEntryAsync(SnapshotInfo entry, string name)
    {
        var panel = EnsureSaveHistoryPanel();
        if (_renamePending || _historyLoading)
        {
            panel.SetStatus("Une opération sur l’historique est déjà en cours.");
            return;
        }
        if (_saves is null)
        {
            panel.SetStatus("Sauvegardes désactivées : aucune modification.");
            return;
        }
        if (!SaveName.TryParse(name, out _))
        {
            panel.SetStatus("Nom invalide : aucune modification.");
            return;
        }

        _renamePending = true;
        panel.SetBusy(true);
        var renamed = false;
        try
        {
            var result = await _saves.RenameAsync(entry.Id, entry.SlotId, name);
            if (result.IsFailure)
            {
                panel.SetStatus($"Renommage refusé ({result.Error?.Code}) : "
                    + $"{result.Error?.Message ?? "aucune modification"}");
                return;
            }
            renamed = true;

            var entries = await ReadHistoryEntriesAsync();
            panel.SetEntries(entries);
            panel.SelectSnapshot(entry.Id);
            panel.SetStatus($"Sauvegarde renommée en « {name} ».");
            SetNotice($"Sauvegarde renommée en « {name} ».");
            Log($"historique : snapshot '{entry.Id.Value:D}' renommé en « {name} » dans le slot '{entry.SlotId.Value}'");
        }
        catch (Exception exception)
        {
            panel.SetStatus(renamed
                ? $"Le nom a été écrit, mais la relecture a échoué : {exception.Message}"
                : $"Renommage impossible : {exception.Message}");
            Log($"historique : exception pendant le renommage : {exception.Message}");
        }
        finally
        {
            PollPersistenceWarnings();
            _renamePending = false;
            panel.SetBusy(false);
        }
    }
}
