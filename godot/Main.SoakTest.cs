using System.Collections.Immutable;
using Godot;
using Libert.AI;
using Libert.Characters;
using Libert.Composition;
using Libert.Content;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Simulation.Entities;
using Libert.Simulation.Randomness;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Time;
using Libert.World;

namespace Libert.Host;

/// <summary>
/// Long-running proof on the real host composition. Two sessions start from the
/// same capture: one runs continuously, the other is stopped and restored every
/// 250 ticks. All storage is in memory and no Godot scene object is touched by
/// the simulated worlds.
/// </summary>
public partial class Main
{
    private const int SoakTestTicks = 1000;
    private const int SoakTestRestoreEvery = 250;

    private bool _soakTest;
    private bool _soakTestStarted;

    private async Task RunSoakTestAsync()
    {
        _soakTestStarted = true;
        SoakWorld? continuous = null;
        SoakWorld? restored = null;
        var continuousPauses = 0;
        var restoredPauses = 0;
        var exitCode = 1;

        try
        {
            var live = RequireSession();
            if (live.State == SessionState.Running)
            {
                var paused = await live.PauseAsync();
                if (paused.IsFailure)
                    throw new InvalidOperationException(
                        $"pause de la session hôte refusée : {paused.Error?.Code}");
            }
            else if (live.State != SessionState.Paused)
            {
                throw new InvalidOperationException(
                    $"session hôte non capturable : {live.State}");
            }

            var captured = live.CaptureNow(SnapshotKind.Decisive);
            if (captured.IsFailure)
                throw new InvalidOperationException(
                    $"capture initiale refusée : {captured.Error?.Code}");

            // Start both sessions at a completed tick with normal speed. A Godot
            // frame may have left a fraction pending; it is not part of this proof.
            var initial = captured.Value with
            {
                PendingDuration = SimulationDuration.Zero,
                PendingFractionalTicks = 0m,
                Speed = SimulationSpeed.Normal,
                ContentVersions = _catalog?.DefinitionVersions
            };
            var versions = _catalog?.DefinitionVersions;
            continuous = await OpenSoakWorldAsync(
                initial, new SoakCaptureWriter(versions));
            restored = await OpenSoakWorldAsync(
                initial, new SoakCaptureWriter(versions));
            AssertSameSoakStore(continuous, restored, 0);
            _hooks.Check(true, "deux sessions issues de la même capture");

            var objectiveIds = continuous.Store.With<NpcObjectiveRuntimeState>().ToArray();
            if (objectiveIds.Length == 0)
                throw new InvalidOperationException(
                    "la composition hôte n'a initialisé aucun runtime PNJ");
            var initialObjectives = objectiveIds.ToDictionary(
                id => id,
                id => continuous.Store.Get<NpcObjectiveRuntimeState>(id).Value);
            AssertNpcProximityPolicy();
            _hooks.Check(true, "les niveaux de proximité respectent les bornes 4/8/12");

            var initialTick = initial.LastCompletedTickIndex ?? -1;
            for (var tick = 1; tick <= SoakTestTicks; tick++)
            {
                continuousPauses += await AdvanceSoakWorldAsync(continuous);
                restoredPauses += await AdvanceSoakWorldAsync(restored);
                if (continuousPauses != restoredPauses)
                    throw new InvalidOperationException(
                        $"les demandes de pause divergent au tick {tick}");

                AssertSameSoakStore(continuous, restored, tick);
                AssertSoakInvariants(continuous, initialTick + tick);
                AssertSoakInvariants(restored, initialTick + tick);

                if (tick == 1)
                {
                    var advanced = objectiveIds.Any(id =>
                        continuous.Store.Get<NpcObjectiveRuntimeState>(id).Value
                        != initialObjectives[id]);
                    if (!advanced)
                        throw new InvalidOperationException(
                            "le runtime PNJ hôte n'a pas avancé au premier tick");
                    _hooks.Check(true, "le runtime PNJ avance dans la composition hôte");
                }

                if (tick % SoakTestRestoreEvery != 0)
                    continue;

                await SaveAndCompareSoakWorldsAsync(continuous, restored, tick);
                var saved = restored.Writer.Last
                    ?? throw new InvalidOperationException(
                        $"aucune capture restaurée disponible au tick {tick}");
                var stopped = await restored.Session.StopAsync();
                if (stopped.IsFailure)
                    throw new InvalidOperationException(
                        $"arrêt de la session restaurée refusé : {stopped.Error?.Code}");
                restored = null;

                restored = await OpenSoakWorldAsync(
                    saved, new SoakCaptureWriter(versions));
                var savedAgain = await restored.Session.SaveAsync();
                if (savedAgain.IsFailure)
                    throw new InvalidOperationException(
                        $"nouvelle sauvegarde après restauration refusée : "
                        + $"{savedAgain.Error?.Code}");
                AssertSameSoakCapture(saved, restored.Writer.Last, tick,
                    "après restauration");
                _hooks.Check(true, $"restauration complète au tick {tick}");
                Log($"soak-test : tick {tick}, capture et restauration identiques");
            }

            _hooks.Check(true, $"{SoakTestTicks} ticks et {SoakTestTicks / SoakTestRestoreEvery} restaurations");
            exitCode = 0;
        }
        catch (Exception exception)
        {
            _hooks.Check(false, exception.Message);
            Log($"soak-test : ÉCHEC, {exception.Message}");
            SetNotice($"Longue course en échec : {exception.Message}");
        }
        finally
        {
            if (continuous is not null && !await StopSoakWorldAsync(continuous))
            {
                exitCode = 1;
                _hooks.Check(false, "arrêt de la session continue");
            }
            if (restored is not null && !await StopSoakWorldAsync(restored))
            {
                exitCode = 1;
                _hooks.Check(false, "arrêt de la session restaurée");
            }
        }

        if (exitCode == 0)
            Log($"soak-test : RÉUSSI, {_hooks.Summary()} ; "
                + $"{continuousPauses} pause(s) dans chaque session");
        GetTree().Quit(exitCode);
    }

    private async Task<SoakWorld> OpenSoakWorldAsync(
        SessionCapture capture, SoakCaptureWriter writer)
    {
        if (capture.Randomness is not { } randomCapture)
            throw new InvalidOperationException(
                "la longue course exige les flux aléatoires de la capture");

        var store = new EntityStore();
        var codecs = SessionCodecs.Build();
        var randomness = new SimulationRandomness(randomCapture.SessionSeed);
        var scheduler = BuildScheduler(store, codecs, randomness,
            () => _habitant, new DomainEventDispatcher(), restoreCapture: capture);
        SessionCoordinator? session = null;
        try
        {
            session = new SessionCoordinator(
                capture.SessionId, scheduler,
                timeSource: new SoakFrozenTimeSource(),
                loopOptions: new SimulationLoopOptions(
                    maxTicksPerUpdate: 100,
                    maxUpdateDuration: TimeSpan.FromSeconds(1)),
                saveOptions: new SessionSaveOptions(writer, automaticInterval: null),
                randomness: randomness);
            var opened = await session.InitializeRestoredAsync(capture);
            if (opened.IsFailure)
                throw new InvalidOperationException(
                    $"ouverture restaurée refusée : {opened.Error?.Code} - {opened.Error?.Message}");

            return new SoakWorld(store, new EntityStoreSystem(store, codecs),
                session, writer);
        }
        catch
        {
            if (session is not null)
            {
                try { await session.StopAsync(); }
                catch { /* Preserve the original failure. */ }
            }
            throw;
        }
    }

    private static async Task<int> AdvanceSoakWorldAsync(SoakWorld world)
    {
        var update = world.Session.Update(
            TimeSpan.FromTicks(world.Session.Clock.Step.Ticks));
        if (update.IsFailure)
            throw new InvalidOperationException(
                $"tick refusé : {update.Error?.Code} - {update.Error?.Message}");
        if (update.Value.TicksExecuted != 1)
            throw new InvalidOperationException(
                $"un update devait exécuter un tick, pas {update.Value.TicksExecuted}");

        var paused = world.Session.State == SessionState.Paused ? 1 : 0;
        if (paused == 1)
        {
            var resumed = await world.Session.ResumeAsync();
            if (resumed.IsFailure)
                throw new InvalidOperationException(
                    $"reprise après pause refusée : {resumed.Error?.Code}");
        }
        if (world.Session.State != SessionState.Running)
            throw new InvalidOperationException(
                $"session non running après le tick : {world.Session.State}");
        return paused;
    }

    private static async Task SaveAndCompareSoakWorldsAsync(
        SoakWorld continuous, SoakWorld restored, int tick)
    {
        var leftSaved = await continuous.Session.SaveAsync();
        if (leftSaved.IsFailure)
            throw new InvalidOperationException(
                $"sauvegarde continue refusée : {leftSaved.Error?.Code}");
        var rightSaved = await restored.Session.SaveAsync();
        if (rightSaved.IsFailure)
            throw new InvalidOperationException(
                $"sauvegarde restaurée refusée : {rightSaved.Error?.Code}");

        var left = continuous.Writer.Last
            ?? throw new InvalidOperationException("la session continue n'a pas écrit");
        var right = restored.Writer.Last
            ?? throw new InvalidOperationException("la session restaurée n'a pas écrit");
        AssertSameSoakCapture(left, right, tick, "après sauvegarde");
    }

    private static void AssertSameSoakStore(
        SoakWorld continuous, SoakWorld restored, int tick)
    {
        var left = continuous.StoreSystem.CaptureState();
        var right = restored.StoreSystem.CaptureState();
        if (left is null || right is null || !string.Equals(
                left, right, StringComparison.Ordinal))
            throw new InvalidOperationException(
                $"l'état complet des entités diffère au tick {tick}");
    }

    private static void AssertSameSoakCapture(
        SessionCapture expected, SessionCapture? actual, int tick, string moment)
    {
        if (actual is null
            || !string.Equals(SessionCapturePayload.ToJson(expected),
                SessionCapturePayload.ToJson(actual), StringComparison.Ordinal))
            throw new InvalidOperationException(
                $"capture différente {moment} au tick {tick}");
    }

    private static void AssertNpcProximityPolicy()
    {
        var focus = new WorldPosition(0, 0);
        var cases = new (long Distance, NpcSimulationLevel Expected)[]
        {
            (0, NpcSimulationLevel.Detailed),
            (4, NpcSimulationLevel.Detailed),
            (5, NpcSimulationLevel.Intermediate),
            (8, NpcSimulationLevel.Intermediate),
            (9, NpcSimulationLevel.Aggregated),
            (12, NpcSimulationLevel.Aggregated)
        };
        foreach (var test in cases)
        {
            var actual = SelectNpcSimulationLevel(
                focus, new WorldPosition(test.Distance, 0), radiusCells: 12);
            if (actual != test.Expected)
                throw new InvalidOperationException(
                    $"niveau de proximité incorrect à distance {test.Distance} : "
                    + $"{actual} au lieu de {test.Expected}");
        }
    }

    private void AssertSoakInvariants(SoakWorld world, long expectedTick)
    {
        var store = world.Store;
        var focusPoint = Interest.FocusPoint(store, _habitant);
        if (store.All().Distinct().Count() != store.Count)
            throw new InvalidOperationException("des identifiants d'entités sont dupliqués");

        foreach (var id in store.With<NpcObjectiveRuntimeState>())
        {
            var runtime = store.Get<NpcObjectiveRuntimeState>(id);
            if (runtime.IsFailure)
                throw new InvalidOperationException(
                    $"runtime PNJ illisible sur l'entité '{id}'");
            var valid = NpcObjectiveRuntimeStateRules.Validate(runtime.Value);
            if (valid.IsFailure)
                throw new InvalidOperationException(
                    $"runtime PNJ invalide sur l'entité '{id}' : {valid.Error?.Code}");
            var needs = store.Get<Needs>(id);
            if (needs.IsFailure)
                throw new InvalidOperationException(
                    $"besoins absents du PNJ avec runtime '{id}'");
            valid = NpcObjectiveRules.ValidateNeeds(needs.Value);
            if (valid.IsFailure)
                throw new InvalidOperationException(
                    $"besoins PNJ invalides sur l'entité '{id}' : {valid.Error?.Code}");
            var location = store.Get<Location>(id);
            var position = location.IsSuccess
                ? location.Value.Position
                : (WorldPosition?)null;
            var projected = position is not null && focusPoint is not null
                && Interest.IsNear(
                    focusPoint.Value, position.Value, NpcObjectiveRadiusCells);
            var expected = projected
                ? SelectNpcSimulationLevel(
                    focusPoint!.Value, position!.Value, NpcObjectiveRadiusCells)
                : runtime.Value.Level;
            if (runtime.Value.Level != expected)
                throw new InvalidOperationException(
                    $"niveau/cadence incohérents sur l'entité '{id}' : "
                    + $"{runtime.Value.Level} au lieu de {expected}");
        }
        foreach (var id in store.With<Needs>())
        {
            var needs = store.Get<Needs>(id);
            if (needs.IsFailure || needs.Value.Hunger is < 0 or > Needs.MaxValue
                || needs.Value.Energy is < 0 or > Needs.MaxValue)
                throw new InvalidOperationException(
                    $"besoins hors bornes sur l'entité '{id}'");
        }
        foreach (var id in store.With<VitalAttributes>())
        {
            var vitals = store.Get<VitalAttributes>(id);
            if (vitals.IsFailure
                || vitals.Value.Health is < 0 or > VitalAttributes.MaxHealth)
                throw new InvalidOperationException(
                    $"santé hors bornes sur l'entité '{id}'");
        }
        foreach (var id in store.With<Location>())
        {
            var location = store.Get<Location>(id);
            if (location.IsFailure)
                throw new InvalidOperationException(
                    $"position illisible sur l'entité '{id}'");
            var position = location.Value.Position;
            if (position.X < WorldMin || position.X > WorldMax
                || position.Y < WorldMin || position.Y > WorldMax)
                throw new InvalidOperationException(
                    $"position hors du monde sur l'entité '{id}' : {position}");
        }

        if (world.Session.LastCompletedTickIndex != expectedTick)
            throw new InvalidOperationException(
                $"tick {world.Session.LastCompletedTickIndex} au lieu de {expectedTick}");
    }

    private async Task<bool> StopSoakWorldAsync(SoakWorld world)
    {
        try
        {
            var stopped = await world.Session.StopAsync();
            if (stopped.IsFailure)
            {
                Log($"soak-test : arrêt refusé : {stopped.Error?.Code}");
                return false;
            }
            return true;
        }
        catch (Exception exception)
        {
            Log($"soak-test : arrêt impossible : {exception.Message}");
            return false;
        }
    }

    private sealed record SoakWorld(
        EntityStore Store,
        EntityStoreSystem StoreSystem,
        SessionCoordinator Session,
        SoakCaptureWriter Writer);

    private sealed class SoakCaptureWriter : ISessionCaptureWriter
    {
        private readonly ImmutableDictionary<ContentId, int>? _versions;

        public SoakCaptureWriter(ImmutableDictionary<ContentId, int>? versions)
            => _versions = versions;

        public SessionCapture? Last { get; private set; }

        public ValueTask<Result> WriteAsync(
            SessionCapture capture, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Last = capture.ContentVersions is null && _versions is not null
                ? capture with { ContentVersions = _versions }
                : capture;
            return ValueTask.FromResult(Result.Success());
        }
    }

    private sealed class SoakFrozenTimeSource : IMonotonicTimeSource
    {
        public long GetTimestamp() => 0;

        public TimeSpan GetElapsedTime(long startingTimestamp, long endingTimestamp)
            => TimeSpan.Zero;
    }
}
