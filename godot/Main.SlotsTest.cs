using Godot;
using Libert.Composition;
using Libert.Content;
using Libert.Core.Snapshots;
using Libert.Persistence.Snapshots;
using Libert.Persistence.Sqlite;
using Libert.Simulation.Sessions;

namespace Libert.Host;

/// <summary>
/// Headless proof for the slot-selection workflow. It uses a separate database
/// and a real Godot panel; the player's database is never opened by this hook.
/// </summary>
public partial class Main
{
    private async Task RunSlotSelectionTestAsync()
    {
        _slotsTestStarted = true;
        SqliteSessionSnapshotStore? testStore = null;
        SlotSelectionPanel? panel = null;

        try
        {
            var session = RequireSession();
            if (session.State == SessionState.Running)
            {
                var paused = await session.PauseAsync();
                RequireSlotSelection(paused.IsSuccess,
                    $"la session doit être figée pour la capture ({paused.Error?.Code})");
            }
            else
            {
                RequireSlotSelection(session.State == SessionState.Paused,
                    $"la session doit être en pause pour le test ({session.State})");
            }

            var captured = session.CaptureNow(SnapshotKind.Manual);
            RequireSlotSelection(captured.IsSuccess,
                $"la capture de test doit être lisible ({captured.Error?.Code})");

            testStore = await OpenSlotSelectionTestStoreAsync();
            var defaultSlot = SaveSlotId.Default;
            var otherSlot = SaveSlotId.Parse("slot-b");
            var versions = _catalog?.DefinitionVersions;

            var defaultWrite = await new SqliteSessionCaptureWriter(
                testStore, gameVersion: "slots-test", universeContext: EraId,
                contentVersions: versions, saveSlotId: defaultSlot)
                .WriteAsync(captured.Value);
            RequireSlotSelection(defaultWrite.IsSuccess,
                $"la sauvegarde du slot default doit être écrite ({defaultWrite.Error?.Code})");

            var otherWrite = await new SqliteSessionCaptureWriter(
                testStore, gameVersion: "slots-test", universeContext: EraId,
                contentVersions: versions, saveSlotId: otherSlot)
                .WriteAsync(captured.Value);
            RequireSlotSelection(otherWrite.IsSuccess,
                $"la sauvegarde du slot secondaire doit être écrite ({otherWrite.Error?.Code})");

            // A syntactically valid JSON object with no capture envelope is accepted
            // by the low-level store, but must be refused by the resume contract.
            // It is newer than the valid secondary save, so a fallback would be visible.
            var invalid = new SessionSnapshot(
                SnapshotId.New(), captured.Value.SessionId, SnapshotKind.Manual,
                SessionSnapshot.CurrentFormatVersion, captured.Value.Instant,
                DateTimeOffset.UtcNow, "{}", "slots-test", EraId,
                SessionSnapshot.IntegrityStatusComplete, otherSlot);
            var invalidWrite = await testStore.SaveAsync(invalid);
            RequireSlotSelection(invalidWrite.IsSuccess,
                $"le fixture adversarial doit être écrit dans la base isolée ({invalidWrite.Error?.Code})");

            var defaultDecision = await SessionResume.DecideAsync(
                testStore, defaultSlot, versions,
                expectedUniverseContext: EraId,
                allowLegacyUniverseContext: _eraName == ContentEraCatalog.DefaultName);
            RequireSlotSelection(defaultDecision.Outcome == ResumeOutcome.Resumable
                    && defaultDecision.Source?.SlotId == defaultSlot,
                "le slot default doit rester reprenable après l'échec du slot secondaire");

            var otherDecision = await SessionResume.DecideAsync(
                testStore, otherSlot, versions,
                expectedUniverseContext: EraId,
                allowLegacyUniverseContext: _eraName == ContentEraCatalog.DefaultName);
            RequireSlotSelection(otherDecision.Outcome == ResumeOutcome.Refused
                    && otherDecision.Capture is null
                    && otherDecision.Source?.SlotId == otherSlot,
                "un snapshot incohérent doit être refusé sans fallback vers l'ancienne sauvegarde");

            RequireSlotSelection(defaultDecision.Source is not null,
                "la décision default doit conserver la source pour le contrôle croisé");
            var crossSlot = await testStore.LoadAsync(
                defaultDecision.Source!.Id, otherSlot);
            RequireSlotSelection(crossSlot.IsSuccess && crossSlot.Value is null,
                "un snapshot du slot default ne doit pas être lu dans slot-b");

            var defaultList = await testStore.ListAsync(null, defaultSlot);
            var otherList = await testStore.ListAsync(null, otherSlot);
            RequireSlotSelection(defaultList.IsSuccess && otherList.IsSuccess,
                "les métadonnées des deux slots doivent être lisibles");

            panel = new SlotSelectionPanel();
            AddChild(panel);
            panel.SetChoices([]);
            RequireSlotSelection(panel.ChoiceCount == 0 && panel.SelectedSlotId is null,
                "le panneau vide doit rester utilisable pour une nouvelle partie ou une recherche");
            // A duplicate choice must not create two ambiguous entries for one slot.
            panel.SetChoices(
            [
                new SlotSelectionPanel.SlotChoice(defaultSlot, defaultList.Value!),
                new SlotSelectionPanel.SlotChoice(defaultSlot, defaultList.Value!),
                new SlotSelectionPanel.SlotChoice(otherSlot, otherList.Value!)
            ]);
            RequireSlotSelection(panel.ChoiceCount == 2,
                "le panneau doit dédupliquer les choix d'un même slot");
            RequireSlotSelection(panel.SelectSlot(otherSlot.Value)
                    && panel.SelectedSlotId == otherSlot.Value,
                "le panneau doit sélectionner exactement le slot demandé");

            string? requestedSlot = null;
            panel.ResumeRequested += slotId => requestedSlot = slotId;
            RequireSlotSelection(panel.RequestSelectedSlot()
                    && requestedSlot == otherSlot.Value,
                "le bouton de reprise doit émettre le slot sélectionné");

            RequireSlotSelection(!panel.SelectSlot("slot-absent")
                    && panel.SelectedSlotId == otherSlot.Value,
                "un slot absent ne doit pas changer la sélection");

            var lookupRaised = false;
            panel.LookupRequested += _ => lookupRaised = true;
            RequireSlotSelection(!panel.RequestLookup(" slot-b ") && !lookupRaised
                    && panel.StatusText.Contains("invalide", StringComparison.OrdinalIgnoreCase),
                "un identifiant avec espaces doit être refusé avant toute lecture");
            RequireSlotSelection(panel.RequestLookup("slot-c") && lookupRaised,
                "un identifiant valide doit être transmis pour une lecture explicite");

            var newGameRaised = false;
            panel.NewGameRequested += () => newGameRaised = true;
            panel.RequestNewGame();
            RequireSlotSelection(newGameRaised,
                "la nouvelle partie doit être un choix explicite distinct de la reprise");

            panel.SetBusy(true);
            RequireSlotSelection(!panel.RequestSelectedSlot(),
                "un second choix ne doit pas être accepté pendant une lecture");
            panel.SetBusy(false);

            var defaultAfter = await testStore.ListAsync(null, defaultSlot);
            var otherAfter = await testStore.ListAsync(null, otherSlot);
            RequireSlotSelection(defaultAfter.IsSuccess && defaultAfter.Value.Count == 1
                    && otherAfter.IsSuccess && otherAfter.Value.Count == 2,
                "les lectures et refus ne doivent écrire aucune sauvegarde");

            Log($"slots-test : {_hooks.Summary()}");
        }
        catch (Exception exception)
        {
            _hooks.Check(false, exception.Message);
            Log($"slots-test : ÉCHEC, {exception.Message}");
        }
        finally
        {
            if (panel is not null)
                panel.QueueFree();
            if (testStore is not null)
            {
                try
                {
                    await testStore.DisposeAsync();
                }
                catch (Exception exception)
                {
                    _hooks.Check(false, $"fermeture de la base de test : {exception.Message}");
                }
            }
        }

        Log($"slots-test : {_hooks.Summary()}");
        GetTree().Quit(_hooks.Passed ? 0 : 1);
    }

    private void RequireSlotSelection(bool condition, string what)
    {
        if (!condition)
            throw new InvalidOperationException(what);
        _hooks.Check(true, what);
    }

    private async Task<SqliteSessionSnapshotStore> OpenSlotSelectionTestStoreAsync()
    {
        var path = ProjectSettings.GlobalizePath("user://test/slots-test.db");
        foreach (var candidate in new[] { path, path + "-wal", path + "-shm", path + "-journal" })
        {
            if (File.Exists(candidate))
                File.Delete(candidate);
        }

        var store = new SqliteSessionSnapshotStore(path, automaticSnapshotsToKeep: 3);
        var opened = await store.InitializeAsync();
        if (opened.IsFailure)
        {
            await store.DisposeAsync();
            throw new InvalidOperationException(
                $"base de test impossible à ouvrir : {opened.Error?.Code}");
        }

        Log($"slots-test : base dédiée {path}");
        return store;
    }
}
