using Godot;
using Libert.Composition;
using Libert.Content;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Economy;
using Libert.Persistence.Sqlite;
using Libert.Simulation.Activities;
using Libert.Simulation.Entities;
using Libert.Simulation.Randomness;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.World;

namespace Libert.Host;

/// <summary>
/// Godot proof that a risky J06 attempt survives a real SQLite save and restore.
/// The source session stays paused while the capture is written and read back.
/// The restored session is replayed first; only then is the paused source resumed
/// for the comparison tick, so a Godot frame cannot advance it during the probe.
/// </summary>
public partial class Main
{
    private bool _j06DeferredRestoreTest;
    private bool _j06DeferredRestoreDone;

    private async Task RunJ06DeferredRestoreTestAsync()
    {
        _j06DeferredRestoreDone = true;
        try
        {
            await RunJ06DeferredRestoreTestCoreAsync();
        }
        catch (Exception exception)
        {
            // RequireJ06DeferredRestore has already recorded a failed check.
            // Record infrastructure exceptions that happened outside it too.
            if (_hooks.Passed)
                _hooks.Check(false, $"rejeu J06 différé : {exception.Message}");
            Log($"rejeu J06 différé : ÉCHEC, {exception.Message}");
        }
        finally
        {
            Log($"rejeu J06 différé : {_hooks.Summary()}");
            SetNotice(_hooks.Passed
                ? "Rejeu J06 vérifié : même risque, corrélation et état."
                : "Rejeu J06 en échec : voir le journal.");
            GetTree().Quit(_hooks.Passed ? 0 : 1);
        }
    }

    private async Task RunJ06DeferredRestoreTestCoreAsync()
    {
        var sourceSession = RequireSession();
        var sourceStore = RequireStore();
        var sourceRuntime = _activityRuntime ?? throw new InvalidOperationException(
            "le rejeu J06 différé exige le runtime d’activités Godot");
        var catalog = _catalog ?? throw new InvalidOperationException(
            "le rejeu J06 différé exige le catalogue de contenus");

        if (sourceSession.State == SessionState.Running)
        {
            var paused = await sourceSession.PauseAsync();
            RequireJ06DeferredRestore(paused.IsSuccess,
                $"la source doit être figée pour la capture ({paused.Error?.Code})");
        }
        else
        {
            RequireJ06DeferredRestore(sourceSession.State == SessionState.Paused,
                $"la source doit être en pause pour la capture ({sourceSession.State})");
        }
        RequireJ06DeferredRestore(sourceRuntime.PendingCount == 0,
            "le rejeu J06 doit partir sans effet différé existant");

        var activityId = ContentId.Parse($"{_eraName}.activity.j06_a06");
        var fetched = catalog.Get(activityId);
        RequireJ06DeferredRestore(fetched.IsSuccess,
            $"la fiche à risque {activityId} doit être chargée ({fetched.Error?.Code})");
        var parsed = ContentActivityDefinition.FromEntry(
            fetched.Value, catalog.Version, catalog);
        RequireJ06DeferredRestore(parsed.IsSuccess,
            $"la fiche à risque {activityId} doit être valide ({parsed.Error?.Code})");
        var definition = parsed.Value;
        RequireJ06DeferredRestore(
            definition.Action == ContentActivityAction.Hunt
                && definition.Resource is not null
                && definition.Tool is not null
                && definition.Consumable is not null,
            "j06_a06 doit être une chasse avec proie, outil et consommable");

        var target = CreateJ06DeferredRestoreTarget(sourceStore, definition);
        var scheduled = ScheduleActivity(activityId, target, SimulationDuration.Zero);
        RequireJ06DeferredRestore(scheduled.IsSuccess,
            $"la chasse J06 doit être planifiée ({scheduled.Error?.Code})");
        var effect = scheduled.Value;
        var correlation = effect.CorrelationId;
        RequireJ06DeferredRestore(correlation != Guid.Empty
                && effect.DueAt == effect.Context.Instant,
            "la planification à délai nul doit conserver une corrélation et une échéance explicites");

        var sourceQueue = sourceStore.Get<DeferredActivityEffectQueue>(_habitant);
        RequireJ06DeferredRestore(sourceQueue.IsSuccess
                && sourceQueue.Value.Effects.Length == 1
                && sourceQueue.Value.Effects[0].Id == effect.Id
                && sourceQueue.Value.Effects[0].CorrelationId == correlation,
            "la file source doit contenir exactement l’effet planifié");

        if (_dynamicRegions is not null)
        {
            var projected = _dynamicRegions.Update();
            RequireJ06DeferredRestore(projected.IsSuccess,
                $"la projection source doit être à jour ({projected.Error?.Code})");
        }

        // CaptureNow writes nowhere. The only database opened below is the
        // hook's own file; the player database is never used by this hook.
        var captured = sourceSession.CaptureNow(SnapshotKind.Manual);
        RequireJ06DeferredRestore(captured.IsSuccess && captured.Value.Randomness is not null,
            $"la capture de la file doit réussir avec sa graine ({captured.Error?.Code})");
        var sourceBefore = CaptureJ06DeferredRestoreState(sourceStore, _dynamicRegions);
        var elapsed = TimeSpan.FromTicks(sourceSession.Clock.Step.Ticks);

        var path = ProjectSettings.GlobalizePath(
            "user://test/j06-deferred-restore-test.db");
        foreach (var candidate in new[] { path, path + "-wal", path + "-shm", path + "-journal" })
        {
            if (File.Exists(candidate))
                File.Delete(candidate);
        }
        Log($"rejeu J06 différé : base isolée {path}");

        SqliteSessionSnapshotStore? testStore = null;
        SessionCoordinator? restoredSession = null;
        EntityStore? restoredStoreForCheck = null;
        J06DeferredRestoreReplay? restoredReplay = null;
        try
        {
            testStore = new SqliteSessionSnapshotStore(path, automaticSnapshotsToKeep: 3);
            var openedStore = await testStore.InitializeAsync();
            RequireJ06DeferredRestore(openedStore.IsSuccess,
                $"la base isolée doit s’ouvrir ({openedStore.Error?.Code})");

            var written = await new SqliteSessionCaptureWriter(
                testStore, gameVersion: "j06-deferred-restore-test",
                universeContext: EraId,
                contentVersions: catalog.DefinitionVersions)
                .WriteAsync(captured.Value, CancellationToken.None);
            RequireJ06DeferredRestore(written.IsSuccess,
                $"la capture doit être écrite dans la base isolée ({written.Error?.Code})");

            var decision = await SessionResume.DecideAsync(
                testStore, catalog.DefinitionVersions,
                expectedUniverseContext: EraId,
                allowLegacyUniverseContext: _eraName == ContentEraCatalog.DefaultName);
            RequireJ06DeferredRestore(
                decision.Outcome == ResumeOutcome.Resumable && decision.Capture is not null,
                $"la sauvegarde isolée doit être relue ({decision.Reason?.Code ?? decision.Outcome.ToString()})");
            var restoreCapture = decision.Capture!;

            var restoredStore = new EntityStore();
            restoredStoreForCheck = restoredStore;
            var codecs = SessionCodecs.Build();
            var restoredRandomness = new SimulationRandomness();
            DynamicRegionStreamer? restoredDynamic = null;
            if (_dynamicWorld)
            {
                restoredDynamic = new DynamicRegionStreamer(
                    restoredStore, codecs, focusProvider: () => _habitant,
                    radiusCells: _simulationRadius,
                    asyncOptions: new DynamicRegionAsyncOptions(
                        () => SessionCodecs.Build()));
            }
            var restoredEvents = new DomainEventDispatcher();
            var composition = BuildScheduler(
                restoredStore, codecs, restoredRandomness, () => _habitant,
                events: restoredEvents, dynamicRegions: restoredDynamic,
                restoreCapture: restoreCapture);
            var restoredRuntime = composition.ActivityRuntime ?? throw new InvalidOperationException(
                "la capture restaurée doit réactiver le runtime d’activités");
            restoredSession = new SessionCoordinator(
                restoreCapture.SessionId, composition.Scheduler,
                randomness: restoredRandomness, saveOptions: null);
            var opened = await restoredSession.InitializeRestoredAsync(restoreCapture);
            RequireJ06DeferredRestore(opened.IsSuccess,
                $"la restauration Godot doit réussir ({opened.Error?.Code})");
            if (restoredDynamic is not null)
            {
                var projected = restoredDynamic.Update();
                RequireJ06DeferredRestore(projected.IsSuccess,
                    $"la projection restaurée doit être à jour ({projected.Error?.Code})");
            }

            RequireJ06DeferredRestore(
                restoredRandomness.SessionSeed == captured.Value.Randomness!.SessionSeed,
                "la graine de session doit être la même après restauration");
            var restoredQueue = restoredStore.Get<DeferredActivityEffectQueue>(_habitant);
            RequireJ06DeferredRestore(restoredQueue.IsSuccess
                    && restoredQueue.Value.Effects.Length == 1
                    && restoredQueue.Value.Effects[0].Id == effect.Id
                    && restoredQueue.Value.Effects[0].CorrelationId == correlation
                    && restoredQueue.Value.Effects[0].DueAt == effect.DueAt,
                "le codec doit restaurer l’effet, son échéance et son CorrelationId");
            var restoredBefore = CaptureJ06DeferredRestoreState(restoredStore, restoredDynamic);
            RequireJ06DeferredRestore(sourceBefore == restoredBefore,
                "l’état sérialisé doit être identique avant le tick de rejeu");

            var restoredFacts = new List<J06DeferredRestoreFact>();
            using (var riskSubscription = restoredEvents.Subscribe<ContentActivityRiskResolved>(
                       "j06-deferred-restore-restored-risk", 0,
                       risk =>
                       {
                           if (risk.CorrelationId == correlation)
                               restoredFacts.Add(J06DeferredRestoreRiskFact(risk));
                       }))
            using (var executedSubscription = restoredEvents.Subscribe<ContentActivityExecuted>(
                       "j06-deferred-restore-restored-executed", 0,
                       executed =>
                       {
                           if (executed.CorrelationId == correlation)
                               restoredFacts.Add(J06DeferredRestoreExecutedFact(executed));
                       }))
            {
                var update = restoredSession.Update(elapsed);
                RequireJ06DeferredRestore(update.IsSuccess,
                    $"le tick restauré doit réussir ({update.Error?.Code})");
                restoredEvents.DispatchPending();
                restoredReplay = new J06DeferredRestoreReplay(
                    CaptureJ06DeferredRestoreState(restoredStore, restoredDynamic),
                    OrderedJ06DeferredRestoreFacts(restoredFacts),
                    restoredSession.Clock.CurrentInstant,
                    restoredSession.LastCompletedTickIndex,
                    update.Value.TicksExecuted,
                    restoredRuntime.PendingCount);
            }
        }
        finally
        {
            // Keep the source paused during all asynchronous cleanup. The source
            // is resumed only after this block, immediately before its own tick.
            if (restoredSession is not null)
            {
                try
                {
                    var stopped = await restoredSession.StopAsync();
                    if (stopped.IsFailure)
                        Log($"rejeu J06 différé : arrêt restauré {stopped.Error?.Code}");
                }
                catch (Exception exception)
                {
                    Log($"rejeu J06 différé : arrêt restauré en exception {exception.Message}");
                }
            }
            if (testStore is not null)
                await testStore.DisposeAsync();
        }

        RequireJ06DeferredRestore(restoredReplay is not null,
            "le rejeu restauré doit produire un résultat mesurable");
        var sourceFacts = new List<J06DeferredRestoreFact>();
        J06DeferredRestoreReplay? sourceReplay = null;
        using (var riskSubscription = _events!.Subscribe<ContentActivityRiskResolved>(
                   "j06-deferred-restore-source-risk", 0,
                   risk =>
                   {
                       if (risk.CorrelationId == correlation)
                           sourceFacts.Add(J06DeferredRestoreRiskFact(risk));
                   }))
        using (var executedSubscription = _events.Subscribe<ContentActivityExecuted>(
                   "j06-deferred-restore-source-executed", 0,
                   executed =>
                   {
                       if (executed.CorrelationId == correlation)
                           sourceFacts.Add(J06DeferredRestoreExecutedFact(executed));
                   }))
        {
            // Do not yield between resume and Update: a Godot frame must not
            // advance the source before the comparison tick. The lifecycle gate
            // is free after the paused capture and the restored cleanup.
            var resumed = sourceSession.ResumeAsync().AsTask().GetAwaiter().GetResult();
            RequireJ06DeferredRestore(resumed.IsSuccess,
                $"la source doit reprendre pour le tick de comparaison ({resumed.Error?.Code})");
            var update = UpdateActiveWorld(elapsed);
            RequireJ06DeferredRestore(update.IsSuccess,
                $"le tick source doit réussir ({update.Error?.Code})");
            _events.DispatchPending();
            sourceReplay = new J06DeferredRestoreReplay(
                CaptureJ06DeferredRestoreState(sourceStore, _dynamicRegions),
                OrderedJ06DeferredRestoreFacts(sourceFacts),
                sourceSession.Clock.CurrentInstant,
                sourceSession.LastCompletedTickIndex,
                update.Value.TicksExecuted,
                sourceRuntime.PendingCount);
        }

        RequireJ06DeferredRestore(sourceReplay is not null,
            "le tick source doit produire un résultat mesurable");
        var left = sourceReplay!;
        var right = restoredReplay!;
        RequireJ06DeferredRestore(left.Facts.Length == 2 && right.Facts.Length == 2
                && left.Facts.Count(fact => fact.Type == "risk") == 1
                && right.Facts.Count(fact => fact.Type == "risk") == 1
                && left.Facts.Count(fact => fact.Type == "executed") == 1
                && right.Facts.Count(fact => fact.Type == "executed") == 1,
            "chaque exécution doit produire un risque et un fait d’exécution");
        RequireJ06DeferredRestore(left.Facts.SequenceEqual(right.Facts),
            "les faits normalisés du risque et de l’exécution doivent être identiques");
        var leftRisk = left.Facts.Single(fact => fact.Type == "risk");
        var rightRisk = right.Facts.Single(fact => fact.Type == "risk");
        RequireJ06DeferredRestore(leftRisk.CorrelationId == correlation
                && rightRisk.CorrelationId == correlation
                && leftRisk.Success == rightRisk.Success,
            "le rejeu doit conserver le CorrelationId et le même tirage");
        RequireJ06DeferredRestore(left.State == right.State && left.State is not null,
            "l’état sérialisé après rejeu doit être identique");
        RequireJ06DeferredRestore(left.Instant == right.Instant
                && left.LastCompletedTickIndex == right.LastCompletedTickIndex
                && left.TicksExecuted == right.TicksExecuted && left.TicksExecuted > 0,
            "les deux coordinateurs doivent avoir exécuté le même nombre de ticks à la même horloge");
        RequireJ06DeferredRestore(left.PendingCount == 0 && right.PendingCount == 0
                && J06DeferredRestoreQueueEmpty(sourceStore, _habitant)
                && J06DeferredRestoreQueueEmpty(restoredStoreForCheck, _habitant),
            "la file de l’effet doit être consommée une seule fois");

        Log($"rejeu J06 différé : corrélation {correlation:D}, succès {leftRisk.Success}, "
            + $"état identique, {left.TicksExecuted} tick(s), file consommée");
    }

    private EntityId CreateJ06DeferredRestoreTarget(
        EntityStore store, ContentActivityDefinition definition)
    {
        var location = store.Get<Location>(_habitant);
        RequireJ06DeferredRestore(location.IsSuccess,
            $"la position du joueur doit être lisible ({location.Error?.Code})");
        var created = store.Create();
        RequireJ06DeferredRestore(created.IsSuccess,
            $"la proie de test doit être créée ({created.Error?.Code})");
        var target = created.Value;
        var prey = definition.Resource!.Value;
        RequireJ06DeferredRestore(store.Add(target,
                new ResourceNode(prey, Quantity: 1, Capacity: 1)).IsSuccess,
            "la proie de test doit avoir un gisement valide");
        RequireJ06DeferredRestore(store.Set(target, location.Value).IsSuccess,
            "la proie de test doit être placée à portée du joueur");
        RequireJ06DeferredRestore(Stocks.Add(store, _habitant,
                definition.Tool!.Value, quantity: 1).IsSuccess,
            "la lance de test doit être ajoutée au stock");
        RequireJ06DeferredRestore(Stocks.Add(store, _habitant,
                definition.Consumable!.Value, quantity: 2).IsSuccess,
            "l’appât de test doit être ajouté au stock");
        return target;
    }

    private static string? CaptureJ06DeferredRestoreState(
        EntityStore store, DynamicRegionStreamer? dynamic)
        => dynamic is null
            ? new EntityStoreSystem(store, SessionCodecs.Build()).CaptureState()
            : dynamic.CaptureState();

    private static bool J06DeferredRestoreQueueEmpty(
        EntityStore? store, EntityId actor)
    {
        if (store is null)
            return false;
        var queue = store.Get<DeferredActivityEffectQueue>(actor);
        return queue.IsSuccess
            ? queue.Value.Effects.Length == 0
            : queue.Error?.Code == "entity.component_missing";
    }

    private static J06DeferredRestoreFact J06DeferredRestoreRiskFact(
        ContentActivityRiskResolved risk)
        => new("risk", risk.OccurredAt.Ticks, risk.CorrelationId, risk.Definition,
            risk.DefinitionVersion, risk.Actor, risk.Target, risk.Action, risk.Success);

    private static J06DeferredRestoreFact J06DeferredRestoreExecutedFact(
        ContentActivityExecuted executed)
        => new("executed", executed.OccurredAt.Ticks, executed.CorrelationId,
            executed.Definition, executed.DefinitionVersion, executed.Actor,
            executed.Target, executed.Action, Success: null);

    private static J06DeferredRestoreFact[] OrderedJ06DeferredRestoreFacts(
        IEnumerable<J06DeferredRestoreFact> facts)
        => facts.OrderBy(fact => fact.Type, StringComparer.Ordinal)
            .ThenBy(fact => fact.Instant)
            .ToArray();

    private void RequireJ06DeferredRestore(bool condition, string message)
    {
        if (!_hooks.Check(condition, message))
            throw new InvalidOperationException(message);
    }

    private sealed record J06DeferredRestoreFact(
        string Type,
        long Instant,
        Guid CorrelationId,
        ContentId Definition,
        int DefinitionVersion,
        EntityId Actor,
        EntityId? Target,
        ContentActivityAction Action,
        bool? Success);

    private sealed record J06DeferredRestoreReplay(
        string? State,
        J06DeferredRestoreFact[] Facts,
        SimulationInstant Instant,
        long? LastCompletedTickIndex,
        int TicksExecuted,
        int PendingCount);
}
