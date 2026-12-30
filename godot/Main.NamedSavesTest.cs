using Godot;
using Libert.Composition;
using Libert.Core.Snapshots;
using Libert.Persistence.Snapshots;
using Libert.Simulation.Sessions;

namespace Libert.Host;

/// <summary>Headless proof of the real named-save panels and host save queue.</summary>
public partial class Main
{
    private bool _namedSavesTest;
    private bool _namedSavesTestStarted;

    private async Task RunNamedSavesTestAsync()
    {
        _namedSavesTestStarted = true;
        try
        {
            await RunNamedSavesTestCoreAsync();
        }
        catch (Exception exception)
        {
            _hooks.Check(false, exception.Message);
            Log($"named-saves-test : ÉCHEC, {exception.Message}");
        }
        finally
        {
            Log($"named-saves-test : {_hooks.Summary()}");
            GetTree().Quit(_hooks.Passed ? 0 : 1);
        }
    }

    private async Task RunNamedSavesTestCoreAsync()
    {
        var session = RequireSession();
        if (session.State == SessionState.Running)
        {
            var paused = await session.PauseAsync();
            RequireNamedSave(paused.IsSuccess,
                $"la session doit être figée pour les sauvegardes de test ({paused.Error?.Code})");
        }
        else
        {
            RequireNamedSave(session.State == SessionState.Paused,
                $"la session de test doit être en pause ({session.State})");
        }

        var store = _saves ?? throw new InvalidOperationException(
            "la base isolée des noms de sauvegarde n'est pas ouverte");
        var namePanel = EnsureSaveNamePanel();
        namePanel.Open("Avant la chasse");
        RequireNamedSave(namePanel.RequestSubmit(),
            "le panneau F5 doit accepter un nom valide");
        RequireNamedSave(_manualSaveOperation is not null,
            "la soumission F5 doit démarrer la vraie opération de sauvegarde");
        await _manualSaveOperation!;

        var manualList = await store.ListAsync(session.Id, SaveSlotId.Default);
        RequireNamedSave(manualList.IsSuccess && manualList.Value.Count == 1,
            "la sauvegarde F5 doit produire une unique ligne manuelle dans default");
        var manualInfo = manualList.Value.Single(info => info.Kind == SnapshotKind.Manual);
        RequireNamedSave(manualInfo.Name?.Value == "Avant la chasse",
            "le nom F5 doit être relu dans les métadonnées");
        var manualSnapshot = await store.LoadAsync(manualInfo.Id, manualInfo.SlotId);
        RequireNamedSave(manualSnapshot.IsSuccess && manualSnapshot.Value is not null,
            "la sauvegarde nommée doit être relue par son identifiant exact");
        var savedManual = manualSnapshot.Value!;
        var payload = savedManual.PayloadJson;
        RequireNamedSave(savedManual.GameVersion == SqliteSessionCaptureWriter.ProductionGameVersion,
            "la sauvegarde F5 doit porter la version de production configurée");

        namePanel.Open("   ");
        RequireNamedSave(!namePanel.RequestSubmit(),
            "un nom vide ou composé d'espaces doit être refusé par le panneau F5");
        RequireNamedSave(namePanel.StatusText.Contains("invalide", StringComparison.OrdinalIgnoreCase),
            "le refus F5 doit expliquer la validation du nom");
        RequireNamedSave((await store.ListAsync(session.Id, SaveSlotId.Default)).Value.Count == 1,
            "un nom invalide ne doit écrire aucune sauvegarde");
        namePanel.Hide();

        var automatic = await session.SaveAsync(SnapshotKind.Automatic);
        RequireNamedSave(automatic.IsSuccess,
            $"la sauvegarde automatique de contrôle doit réussir ({automatic.Error?.Code})");
        var allSaves = await store.ListAsync(session.Id, SaveSlotId.Default);
        var automaticInfo = allSaves.Value.Single(info => info.Kind == SnapshotKind.Automatic);
        RequireNamedSave(automaticInfo.Name is null,
            "une sauvegarde automatique ne doit pas hériter du nom F5");

        var history = EnsureSaveHistoryPanel();
        var entries = await ReadHistoryEntriesAsync();
        history.SetEntries(entries);
        RequireNamedSave(history.EntryCount == entries.Length && entries.Length >= 2,
            "l'historique doit afficher les sauvegardes lues depuis les slots connus");
        RequireNamedSave(history.SelectSnapshot(manualInfo.Id),
            "l'historique doit pouvoir sélectionner le snapshot exact");
        history.SetSaveName("Renommée");
        RequireNamedSave(history.RequestRename(),
            "le panneau historique doit accepter un nouveau nom valide");
        RequireNamedSave(_historyRenameOperation is not null,
            "le renommage doit passer par l'opération hôte asynchrone");
        await _historyRenameOperation!;

        var renamed = await store.LoadAsync(manualInfo.Id, SaveSlotId.Default);
        RequireNamedSave(renamed.IsSuccess
                && renamed.Value is not null
                && renamed.Value.Name?.Value == "Renommée"
                && renamed.Value.PayloadJson == payload,
            "le renommage doit changer le libellé sans changer le payload");

        history.SetSaveName("");
        RequireNamedSave(!history.RequestRename(),
            "le panneau historique doit refuser un nom vide");
        RequireNamedSave((await store.LoadAsync(manualInfo.Id, SaveSlotId.Default)).Value?.Name?.Value
                == "Renommée",
            "un renommage invalide ne doit modifier aucune ligne");

        var otherSlot = SaveSlotId.Parse("slot-b");
        var other = new SessionSnapshot(
            SnapshotId.New(), savedManual.SessionId, SnapshotKind.Manual,
            savedManual.FormatVersion, savedManual.SimulationInstant,
            savedManual.SavedAtUtc, payload, savedManual.GameVersion,
            savedManual.UniverseContext, savedManual.IntegrityStatus,
            otherSlot, SaveName.Parse("autre"));
        RequireNamedSave((await store.SaveAsync(other)).IsSuccess,
            "le fixture inter-slot doit être écrit dans la base isolée");
        var crossSlot = await _saveHistory!.RenameAsync(manualInfo.Id, otherSlot, "mauvais");
        RequireNamedSave(crossSlot.Error?.Code == "persistence.snapshot_not_found",
            "un renommage inter-slot doit être refusé sans fallback");
        RequireNamedSave((await store.LoadAsync(manualInfo.Id, SaveSlotId.Default)).Value?.Name?.Value
                == "Renommée"
            && (await store.LoadAsync(other.Id, otherSlot)).Value?.Name?.Value == "autre",
            "le refus inter-slot ne doit modifier aucune des deux sauvegardes");

        Log("named-saves-test : F5, historique, payload stable et refus adversariaux vérifiés");
    }

    private void RequireNamedSave(bool condition, string what)
    {
        if (!condition)
            throw new InvalidOperationException(what);
        _hooks.Check(true, what);
    }
}
