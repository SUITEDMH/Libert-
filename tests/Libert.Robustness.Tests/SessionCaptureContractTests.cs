using Libert.AI;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Time;

namespace Libert.Robustness.Tests;

/// <summary>
/// Third robustness wave, session angle: the capture is the object a host
/// stores on disk and hands back later, possibly built by another version of
/// the game. These tests pin what a session must refuse to restore, so that
/// a foreign or damaged capture never becomes a world that runs differently
/// without anybody noticing.
/// </summary>
public sealed class SessionCaptureContractTests
{
    private static async Task<TestWorld> SavedWorldAsync(ulong seed)
    {
        var world = new TestWorld(seed: seed);
        await world.InitializeAsync();

        Assert.True(world.Session.Update(TimeSpan.FromSeconds(2)).IsSuccess);
        var save = await world.Session.SaveAsync();
        Assert.True(save.IsSuccess, $"sauvegarde refusée : {save.Error?.Code}");
        Assert.NotNull(world.Writer.Last);
        return world;
    }

    private static async Task<Result> RestoreIntoAFreshSessionAsync(SessionCapture capture)
    {
        // The target is empty but carries the capture's identity: without the
        // same id, the session mismatch answers first and the fact would only
        // ever prove that check instead of the one it names.
        var target = new TestWorld(seed: 5ul, id: capture.SessionId);
        return await target.Session.InitializeRestoredAsync(capture);
    }

    [Fact]
    public async Task ACaptureOfAnotherSession_IsRefused()
    {
        // Session id is the identity a host uses to find a save: restoring a
        // capture under another id would duplicate a world.
        var source = await SavedWorldAsync(41ul);
        var capture = source.Writer.Last!;

        // A target with its own identity, so the capture belongs to somebody
        // else: this is the one fact where the ids must differ.
        var target = new TestWorld(seed: 5ul);
        var refused = await target.Session.InitializeRestoredAsync(capture);

        Assert.True(refused.IsFailure);
        Assert.Equal("session.capture_mismatch", refused.Error!.Code);
    }

    [Fact]
    public async Task ACaptureTakenBeforeTheSessionStarted_IsRefused()
    {
        // A capture in the Created state holds no world: accepting it would
        // pretend to restore something that never ran.
        var source = await SavedWorldAsync(42ul);
        var capture = source.Writer.Last!;

        var refused = await RestoreIntoAFreshSessionAsync(
            capture with { State = SessionState.Created });

        Assert.True(refused.IsFailure);
        Assert.Equal("session.invalid_capture", refused.Error!.Code);
    }

    [Fact]
    public async Task ACaptureTakenAfterTheSessionStopped_IsRefused()
    {
        var source = await SavedWorldAsync(43ul);
        var capture = source.Writer.Last!;

        var refused = await RestoreIntoAFreshSessionAsync(
            capture with { State = SessionState.Stopped });

        Assert.True(refused.IsFailure);
        Assert.Equal("session.invalid_capture", refused.Error!.Code);
    }

    [Fact]
    public async Task ACaptureFromAnotherSimulationStep_IsRefused()
    {
        // The step is part of the rules of a world: replaying a save with
        // another step gives another world, tick for tick.
        var source = await SavedWorldAsync(44ul);
        var capture = source.Writer.Last!;

        var refused = await RestoreIntoAFreshSessionAsync(
            capture with { Step = new SimulationDuration(capture.Step.Ticks * 2) });

        Assert.True(refused.IsFailure);
        Assert.Equal("session.capture_step_mismatch", refused.Error!.Code);
    }

    [Fact]
    public async Task ACaptureWithRandomnessForASessionWithoutOne_IsRefused()
    {
        // Half the world drawing dice and the other half not is not a state
        // the engine can honour: the two sides must agree before anything is
        // started.
        var source = await SavedWorldAsync(45ul);
        var capture = source.Writer.Last!;
        Assert.NotNull(capture.Randomness);

        var store = new EntityStore();
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(new NeedsSystem(store)).IsSuccess);

        var session = new SessionCoordinator(
            capture.SessionId,
            scheduler,
            timeSource: new TestWorld.FrozenTimeSource(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
            saveOptions: new SessionSaveOptions(
                new TestWorld.RecordingWriter(), automaticInterval: null),
            randomness: null);

        var refused = await session.InitializeRestoredAsync(capture);

        Assert.True(refused.IsFailure);
        Assert.Equal("session.randomness_mismatch", refused.Error!.Code);
    }

    [Fact]
    public async Task OutOfRangeTimeValues_AreAllRefused()
    {
        // Every time field of a capture is bounded by the clock's own rules.
        // A capture that ignores them must be refused before a single system
        // is started, whatever field is at fault.
        var source = await SavedWorldAsync(46ul);
        var capture = source.Writer.Last!;

        var variants = new[]
        {
            capture with { Instant = new SimulationInstant(-1) },
            capture with { LastCompletedTickIndex = -1 },
            capture with { PendingDuration = new SimulationDuration(-1) },
            capture with { PendingFractionalTicks = 1m }
        };

        foreach (var variant in variants)
        {
            var refused = await RestoreIntoAFreshSessionAsync(variant);

            Assert.True(refused.IsFailure);
            Assert.Equal("session.invalid_capture", refused.Error!.Code);
        }
    }

    [Fact]
    public async Task ARestoredSession_KeepsItsIdentityAndSavesAgain()
    {
        // The whole point of the campaign: save, close, reopen, and go on.
        // The second save must carry the same session, and must not go back
        // in time.
        var source = await SavedWorldAsync(47ul);
        var capture = source.Writer.Last!;
        var restoredInstant = capture.Instant;

        await source.RestoreFromLastCaptureAsync();
        Assert.Equal(capture.SessionId, source.Session.Id);

        Assert.True(source.Session.Update(TimeSpan.FromSeconds(2)).IsSuccess);
        var save = await source.Session.SaveAsync();

        Assert.True(save.IsSuccess, $"seconde sauvegarde refusée : {save.Error?.Code}");
        var again = source.Writer.Last!;
        Assert.Equal(capture.SessionId, again.SessionId);
        Assert.True(again.Instant.Ticks >= restoredInstant.Ticks,
            $"l'instant restauré ne doit pas reculer : {restoredInstant.Ticks} puis {again.Instant.Ticks}");
        Assert.NotNull(again.Randomness);
    }
}
