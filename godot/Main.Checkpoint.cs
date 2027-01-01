using Godot;
using Libert.Composition;
using Libert.Content;
using Libert.Core.Entities;
using Libert.Core.Messaging;
using Libert.Core.Snapshots;
using Libert.Persistence.Snapshots;
using Libert.Persistence.Sqlite;
using Libert.Simulation.Entities;
using Libert.Simulation.Randomness;
using Libert.Simulation.Sessions;

namespace Libert.Host;

/// <summary>
/// Player checkpoint command and its isolated headless proof. The checkpoint is
/// a new snapshot in a fixed host slot; it never replaces the default save.
/// Slot selection can explicitly resume this slot without changing write routing.
/// </summary>
public partial class Main
{
    private static readonly SaveSlotId CheckpointSlot = SaveSlotId.Parse("checkpoint");

    private bool _checkpointTest;
    private bool _checkpointTestDone;
    private bool _checkpointWasDown;
    private bool _checkpointPending;

    private void PollCheckpointKey()
    {
        var checkpointDown = Input.IsPhysicalKeyPressed(Key.F6);
        if (checkpointDown && !_checkpointWasDown)
            RequestCheckpoint();
        _checkpointWasDown = checkpointDown;
    }

    private void RequestCheckpoint()
    {
        if (_session is not { } session)
        {
            SetNotice("Pas de session : rien à mettre en checkpoint.");
            return;
        }
        if (_checkpointPending)
            return;
        if (_sessionWriter is null)
        {
            SetNotice("Checkpoint impossible : sauvegardes désactivées.");
            return;
        }

        _checkpointPending = true;
        _ = SaveCheckpointAsync(session);
    }

    private async Task SaveCheckpointAsync(SessionCoordinator session)
    {
        try
        {
            var saved = await session.SaveAsync(SnapshotKind.Checkpoint);
            if (saved.IsSuccess)
            {
                var slot = _hostWorlds.TryGetValue(session.Id, out var entry)
                    ? entry.CheckpointSaveSlot
                    : _playerWorldsEnabled
                        ? WorldCheckpointSaveSlot(session.Id)
                        : CheckpointSlot;
                Log($"sauvegardes : checkpoint enregistré dans le slot '{slot.Value}'");
                SetNotice("Checkpoint enregistré sans remplacer la sauvegarde existante.");
                return;
            }

            Log($"sauvegardes : checkpoint refusé ({saved.Error?.Code} - "
                + $"{saved.Error?.Message})");
            SetNotice($"Checkpoint impossible : {saved.Error?.Code}");
        }
        catch (Exception exception)
        {
            Log($"sauvegardes : exception pendant le checkpoint : {exception.Message}");
            SetNotice("Checkpoint impossible : voir le journal.");
        }
        finally
        {
            PollPersistenceWarnings();
            _checkpointPending = false;
        }
    }

    private static void ResetCheckpointTestDatabase(string path)
    {
        foreach (var candidate in new[] { path, path + "-wal", path + "-shm", path + "-journal" })
        {
            if (File.Exists(candidate))
                File.Delete(candidate);
        }
    }

    private async Task RunCheckpointTestAsync()
    {
        _checkpointTestDone = true;
        try
        {
            await RunCheckpointTestCoreAsync();
        }
        catch (Exception exception)
        {
            FailCheckpoint(exception.Message);
        }
    }

    private async Task RunCheckpointTestCoreAsync()
    {
        var session = RequireSession();
        if (session.State == SessionState.Running)
        {
            var paused = await session.PauseAsync();
            RequireCheckpointTest(paused.IsSuccess,
                $"pause de la session de test refusée : {paused.Error?.Code}");
        }
        else
        {
            RequireCheckpointTest(session.State == SessionState.Paused,
                $"session de test non capturable : {session.State}");
        }

        var store = _saves
            ?? throw new InvalidOperationException("la base de test checkpoint n'est pas ouverte");

        // Start with a real manual save in the legacy default slot. The test
        // database was reset during startup, so this is its only default row.
        var manual = await session.SaveAsync(SnapshotKind.Manual);
        RequireCheckpointTest(manual.IsSuccess,
            $"sauvegarde manuelle de test refusée : {manual.Error?.Code}");
        var defaultBefore = await store.ListAsync(session.Id, SaveSlotId.Default);
        RequireCheckpointTest(defaultBefore.IsSuccess && defaultBefore.Value.Count == 1,
            "la sauvegarde manuelle de test doit être l'unique ligne du slot default");
        var manualInfo = defaultBefore.Value[0];
        var manualSnapshot = await store.LoadAsync(manualInfo.Id, SaveSlotId.Default);
        RequireCheckpointTest(manualSnapshot.IsSuccess && manualSnapshot.Value is not null,
            "la sauvegarde manuelle ne peut pas être relue");
        var manualPayload = manualSnapshot.Value!.PayloadJson;
        RequireCheckpointTest(
            manualSnapshot.Value!.GameVersion == SqliteSessionCaptureWriter.ProductionGameVersion,
            "la sauvegarde manuelle doit porter la version de production");

        // Two requests at once exercise the existing ordered save queue. They
        // must produce two distinct checkpoint rows, never a replacement.
        var checkpointWrites = await Task.WhenAll(
            session.SaveAsync(SnapshotKind.Checkpoint).AsTask(),
            session.SaveAsync(SnapshotKind.Checkpoint).AsTask());
        RequireCheckpointTest(checkpointWrites.All(result => result.IsSuccess),
            $"un checkpoint concurrent a été refusé : "
                + $"{checkpointWrites.FirstOrDefault(result => result.IsFailure).Error?.Code}");

        var defaultAfter = await store.ListAsync(session.Id, SaveSlotId.Default);
        var checkpoints = await store.ListAsync(session.Id, CheckpointSlot);
        RequireCheckpointTest(defaultAfter.IsSuccess
                && defaultAfter.Value.Count == 1
                && defaultAfter.Value[0].Id == manualInfo.Id,
            "le checkpoint a remplacé ou modifié la sauvegarde manuelle");
        RequireCheckpointTest(checkpoints.IsSuccess
                && checkpoints.Value.Count == 2
                && checkpoints.Value.Select(info => info.Id).Distinct().Count() == 2,
            "les deux checkpoints doivent rester distincts");

        var manualAfter = await store.LoadAsync(manualInfo.Id, SaveSlotId.Default);
        RequireCheckpointTest(manualAfter.IsSuccess
                && manualAfter.Value?.PayloadJson == manualPayload,
            "la charge utile de la sauvegarde manuelle a changé");

        var checkpointInfo = checkpoints.Value[0];
        var manualInCheckpointSlot = await store.LoadAsync(manualInfo.Id, CheckpointSlot);
        var checkpointInDefaultSlot = await store.LoadAsync(checkpointInfo.Id, SaveSlotId.Default);
        RequireCheckpointTest(manualInCheckpointSlot.IsSuccess
                && manualInCheckpointSlot.Value is null
                && checkpointInDefaultSlot.IsSuccess
                && checkpointInDefaultSlot.Value is null,
            "une lecture croisée entre slots ne doit pas faire de fallback");

        var checkpointSnapshot = await store.LoadAsync(checkpointInfo.Id, CheckpointSlot);
        RequireCheckpointTest(checkpointSnapshot.IsSuccess && checkpointSnapshot.Value is not null,
            "le checkpoint ne peut pas être relu dans son slot");
        var checkpointCapture = SqliteSessionCaptureWriter.ReadCapture(checkpointSnapshot.Value!);
        RequireCheckpointTest(checkpointCapture.IsSuccess
                && checkpointCapture.Value.Kind == SnapshotKind.Checkpoint
                && checkpointSnapshot.Value!.SlotId == CheckpointSlot
                && checkpointSnapshot.Value.GameVersion
                    == SqliteSessionCaptureWriter.ProductionGameVersion,
            "le snapshot relu n'est pas un checkpoint de son slot dédié avec la version de production");

        // The ordinary resume path still selects the manual save. Only an
        // explicit checkpoint-slot decision can select the checkpoint.
        var defaultDecision = await SessionResume.DecideAsync(
            store, SaveSlotId.Default, _catalog?.DefinitionVersions,
            expectedUniverseContext: EraId,
            allowLegacyUniverseContext: _eraName == ContentEraCatalog.DefaultName);
        RequireCheckpointTest(defaultDecision.Outcome == ResumeOutcome.Resumable
                && defaultDecision.Source?.Id == manualInfo.Id,
            "le checkpoint a changé la reprise par défaut");

        var checkpointDecision = await SessionResume.DecideAsync(
            store, CheckpointSlot, _catalog?.DefinitionVersions,
            expectedUniverseContext: EraId,
            allowLegacyUniverseContext: _eraName == ContentEraCatalog.DefaultName);
        RequireCheckpointTest(checkpointDecision.Outcome == ResumeOutcome.Resumable
                && checkpointDecision.Capture is not null
                && checkpointDecision.Source?.SlotId == CheckpointSlot,
            $"la reprise du checkpoint a été refusée : "
                + $"{checkpointDecision.Reason?.Code ?? checkpointDecision.Outcome.ToString()}");

        await RestoreCheckpointForTestAsync(checkpointDecision.Capture!);

        _hooks.Check(true,
            "checkpoint : métier et runtime restaurés selon la capture, présente ou absente");
        _hooks.Check(true,
            "sauvegarde manuelle conservée, checkpoints distincts, slots isolés et restauration");
        Log("checkpoint-test : RÉUSSI, sauvegarde default intacte et checkpoint restaurable");
        SetNotice("Checkpoint distinct vérifié et restauré.");
        GetTree().Quit(0);
    }

    private async Task RestoreCheckpointForTestAsync(SessionCapture capture)
    {
        var restoredStore = new EntityStore();
        var codecs = SessionCodecs.Build();
        var randomness = new SimulationRandomness();
        DynamicRegionStreamer? restoredDynamic = null;
        if (_dynamicWorld)
        {
            restoredDynamic = new DynamicRegionStreamer(
                restoredStore, codecs, focusProvider: () => _habitant,
                radiusCells: _simulationRadius);
        }

        var composition = BuildScheduler(
            restoredStore, codecs, randomness, () => _habitant,
            events: new DomainEventDispatcher(), dynamicRegions: restoredDynamic,
            restoreCapture: capture);
        var restored = new SessionCoordinator(
            capture.SessionId, composition.Scheduler,
            randomness: randomness, saveOptions: null);
        var sourceWorld = _dynamicRegions?.ArchiveStore ?? RequireStore();
        try
        {
            var opened = await restored.InitializeRestoredAsync(capture);
            RequireCheckpointTest(opened.IsSuccess,
                $"restauration du checkpoint refusée : {opened.Error?.Code}");
            if (restoredDynamic is not null)
            {
                var projected = restoredDynamic.Update();
                RequireCheckpointTest(projected.IsSuccess,
                    $"projection dynamique du checkpoint refusée : {projected.Error?.Code}");
            }

            var restoredWorld = restoredDynamic?.ArchiveStore ?? restoredStore;
            var activityProblems = CheckActivityRuntimeRestoration(
                capture, sourceWorld, restoredWorld, composition, _habitant,
                expectRuntime: ActivityRuntimeComposition.ShouldRegisterForCapture(capture),
                compareSourceCapture: true);
            RequireCheckpointTest(activityProblems.Count == 0,
                string.Join("; ", activityProblems));
            var sourceState = new EntityStoreSystem(sourceWorld, codecs).CaptureState();
            var restoredState = new EntityStoreSystem(restoredWorld, codecs).CaptureState();
            RequireCheckpointTest(sourceState == restoredState,
                "l'état du monde diffère après restauration du checkpoint");
            RequireCheckpointTest(restored.Clock.CurrentInstant == capture.Instant
                    && restored.LastCompletedTickIndex == capture.LastCompletedTickIndex,
                "l'horloge ou le tick diffère après restauration du checkpoint");
        }
        finally
        {
            await restored.StopAsync();
        }

        var withoutRuntimeProblems = await CheckActivityRuntimeWithoutRuntimeAsync(
            capture, sourceWorld);
        RequireCheckpointTest(withoutRuntimeProblems.Count == 0,
            string.Join("; ", withoutRuntimeProblems));
        Log("checkpoint-test : métier et runtime vérifiés avec runtime présent et absent");
    }

    private static void RequireCheckpointTest(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private void FailCheckpoint(string reason)
    {
        _hooks.Check(false, $"checkpoint-test : {reason}");
        Log($"checkpoint-test : ÉCHEC, {reason}");
        SetNotice($"Checkpoint en échec : {reason}");
        GetTree().Quit(1);
    }
}
