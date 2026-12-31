using Godot;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Simulation.Sessions;
using Libert.Simulation.Time;

namespace Libert.Host;

/// <summary>
/// Headless host proof for the multi-world coordinator. The two worlds are
/// restored through the real host scheduler and entity-store composition, with
/// distinct session ids. This is an orchestration proof, not a player-facing
/// world-switch menu.
/// </summary>
public partial class Main
{
    private bool _multiWorldTest;
    private bool _multiWorldTestStarted;

    private async Task RunMultiWorldTestAsync()
    {
        _multiWorldTestStarted = true;
        SoakWorld? first = null;
        SoakWorld? second = null;
        WorldCoordinator? coordinator = null;
        var exitCode = 1;

        void Check(bool condition, string message)
        {
            _hooks.Check(condition, message);
            if (!condition)
                throw new InvalidOperationException(message);
        }

        void CheckResult(Result result, string message)
            => Check(result.IsSuccess,
                $"{message} ({result.Error?.Code ?? "résultat invalide"})");

        try
        {
            // Keep the visible host session out of the proof. The two additional
            // worlds below are the only sessions that the coordinator advances.
            var live = RequireSession();
            if (live.State == SessionState.Running)
                CheckResult(await live.PauseAsync(), "la session hôte doit être mise en pause");
            else if (live.State != SessionState.Paused)
                throw new InvalidOperationException(
                    $"session hôte non capturable : {live.State}");

            var captured = live.CaptureNow(SnapshotKind.Decisive);
            Check(captured.IsSuccess, "la capture hôte initiale doit être lisible");
            var initial = captured.Value with
            {
                PendingDuration = SimulationDuration.Zero,
                PendingFractionalTicks = 0m,
                Speed = SimulationSpeed.Normal,
                ContentVersions = _catalog?.DefinitionVersions
            };

            // OpenSoakWorldAsync uses the real host composition. Changing only
            // the session id makes two independent worlds from the same valid
            // capture instead of two restore targets for the same session.
            first = await OpenSoakWorldAsync(
                initial with { SessionId = SessionId.New() },
                new SoakCaptureWriter(_catalog?.DefinitionVersions));
            second = await OpenSoakWorldAsync(
                initial with { SessionId = SessionId.New() },
                new SoakCaptureWriter(_catalog?.DefinitionVersions));

            // Registration accepts paused worlds. Pausing here is explicit and
            // does not reset either restored clock or system state.
            foreach (var world in new[] { first, second })
            {
                if (world!.Session.State == SessionState.Running)
                    CheckResult(await world.Session.PauseAsync(),
                        "chaque monde restauré doit être mis en veille");
                else if (world.Session.State != SessionState.Paused)
                    throw new InvalidOperationException(
                        $"monde restauré non capturable : {world.Session.State}");
            }

            coordinator = new WorldCoordinator();
            CheckResult(await coordinator.RegisterAsync(first.Session),
                "le premier monde doit être enregistré");
            CheckResult(await coordinator.RegisterAsync(second.Session),
                "le second monde doit être enregistré");
            CheckResult(await coordinator.ActivateAsync(first.Session.Id),
                "le premier monde doit devenir actif");

            var firstTick = first.Session.LastCompletedTickIndex;
            var secondTick = second.Session.LastCompletedTickIndex;
            var firstExpectedTick = (firstTick ?? -1) + 1;
            var secondExpectedTick = (secondTick ?? -1) + 1;
            var secondInstant = second.Session.Clock.CurrentInstant;
            var secondPending = second.Session.Clock.PendingDuration;
            var secondFraction = second.Session.Clock.PendingFractionalTicks;
            Log($"multi-world-test : ticks initiaux premier={firstTick?.ToString() ?? "null"}, "
                + $"second={secondTick?.ToString() ?? "null"}");

            var firstUpdate = coordinator.Update(
                TimeSpan.FromTicks(first.Session.Clock.Step.Ticks));
            Check(firstUpdate.IsSuccess, "le premier monde doit accepter son update");
            Check(firstUpdate.Value.TicksExecuted == 1,
                "le premier update doit exécuter exactement un tick");
            Log($"multi-world-test : après update premier={first.Session.LastCompletedTickIndex?.ToString() ?? "null"}, "
                + $"second={second.Session.LastCompletedTickIndex?.ToString() ?? "null"}");
            Check(first.Session.LastCompletedTickIndex == firstExpectedTick,
                "le premier monde doit avancer d'un tick");
            Check(second.Session.LastCompletedTickIndex == secondTick,
                "le monde en veille ne doit pas avancer de tick");
            Check(second.Session.Clock.CurrentInstant == secondInstant
                && second.Session.Clock.PendingDuration == secondPending
                && second.Session.Clock.PendingFractionalTicks == secondFraction,
                "l'horloge et le temps en attente du monde en veille doivent être conservés");

            CheckResult(await coordinator.ActivateAsync(second.Session.Id),
                "le second monde doit prendre le relais");
            Check(first.Session.State == SessionState.Paused
                && second.Session.State == SessionState.Running,
                "le changement de monde doit mettre l'ancien monde en pause");
            var firstTickAfterSwitch = first.Session.LastCompletedTickIndex;
            var firstInstantAfterSwitch = first.Session.Clock.CurrentInstant;

            var secondUpdate = coordinator.Update(
                TimeSpan.FromTicks(second.Session.Clock.Step.Ticks));
            Check(secondUpdate.IsSuccess, "le second monde doit accepter son update");
            Check(secondUpdate.Value.TicksExecuted == 1,
                "le second update doit exécuter exactement un tick");
            Check(second.Session.LastCompletedTickIndex == secondExpectedTick,
                "le second monde doit avancer d'un tick");
            Check(first.Session.LastCompletedTickIndex == firstTickAfterSwitch
                && first.Session.Clock.CurrentInstant == firstInstantAfterSwitch,
                "le monde redevenu en veille doit conserver son horloge");

            // The first world is now standby, while the second is active. A save
            // addressed to the first world must use only its own writer.
            CheckResult(await coordinator.SaveAsync(first.Session.Id),
                "la sauvegarde du monde en veille doit être acceptée");
            Check(first.Writer.Last?.SessionId == first.Session.Id,
                "le writer du premier monde doit recevoir sa capture");
            Check(second.Writer.Last is null,
                "la sauvegarde du monde en veille ne doit pas écrire le second writer");
            CheckResult(await coordinator.SaveActiveAsync(),
                "la sauvegarde du monde actif doit être acceptée");
            Check(second.Writer.Last?.SessionId == second.Session.Id,
                "le writer du second monde doit recevoir sa capture");

            Check(coordinator.ActiveWorldId == second.Session.Id,
                "les sauvegardes ne doivent pas changer le monde actif");
            exitCode = 0;
        }
        catch (Exception exception)
        {
            _hooks.Check(false, exception.Message);
            Log($"multi-world-test : ÉCHEC, {exception.Message}");
            exitCode = 1;
        }
        finally
        {
            // Stop only worlds that still exist. Coordinator.StopAsync unregisters
            // them; a directly opened world is stopped when registration failed.
            foreach (var world in new[] { first, second })
            {
                if (world is null || world.Session.State == SessionState.Stopped)
                    continue;
                try
                {
                    var stopped = coordinator is not null
                        && coordinator.WorldIds.Contains(world.Session.Id)
                        ? await coordinator.StopAsync(world.Session.Id)
                        : await world.Session.StopAsync();
                    if (stopped.IsFailure)
                    {
                        exitCode = 1;
                        _hooks.Check(false,
                            $"arrêt du monde {world.Session.Id} : {stopped.Error?.Code}");
                    }
                }
                catch (Exception exception)
                {
                    exitCode = 1;
                    _hooks.Check(false, $"arrêt du monde impossible : {exception.Message}");
                }
            }

            Log($"multi-world-test : {(exitCode == 0 ? "RÉUSSI" : "ÉCHEC")}, "
                + $"{_hooks.Summary()}");
            GetTree().Quit(exitCode);
        }
    }
}
