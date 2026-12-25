using Libert.Core.Identity;
using Libert.Core.Snapshots;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.Simulation.Tests.Scheduling;
using Libert.Simulation.Time;
using Xunit;

namespace Libert.Simulation.Tests.Sessions;

/// <summary>
/// The capture that writes nothing: what the host's own checks use, so that proving
/// a resume does not mean writing a save into the player's database first.
/// </summary>
public sealed class SessionCaptureNowTests
{
    private sealed class StillTime : IMonotonicTimeSource
    {
        public long GetTimestamp() => 0;

        public TimeSpan GetElapsedTime(long startingTimestamp, long endingTimestamp)
            => TimeSpan.FromTicks(endingTimestamp - startingTimestamp);
    }

    private static (SessionCoordinator Session, FakeSystem System) Coordinator(
        SessionId? id = null)
    {
        var scheduler = new SimulationScheduler();
        var system = new FakeSystem("test.first", isCritical: false);
        Assert.True(scheduler.Register(system).IsSuccess);
        return (new SessionCoordinator(id ?? SessionId.New(), scheduler,
            timeSource: new StillTime(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100)), system);
    }

    [Fact]
    public async Task ACaptureNow_CarriesTheSessionAndItsClock()
    {
        var (session, _) = Coordinator();
        Assert.True((await session.InitializeAsync()).IsSuccess);
        Assert.True(session.Update(TimeSpan.FromSeconds(2.5)).IsSuccess);

        var capture = session.CaptureNow(SnapshotKind.Decisive);

        Assert.True(capture.IsSuccess, capture.Error?.Message);
        Assert.Equal(session.Id, capture.Value.SessionId);
        Assert.Equal(SnapshotKind.Decisive, capture.Value.Kind);
        Assert.Equal(session.Clock.CurrentInstant, capture.Value.Instant);
        Assert.Equal(session.LastCompletedTickIndex, capture.Value.LastCompletedTickIndex);
        Assert.Equal(session.State, capture.Value.State);
        Assert.Equal(session.Clock.Step, capture.Value.Step);
    }

    [Fact]
    public async Task ACaptureNow_WritesNothing()
    {
        var (session, _) = Coordinator();
        Assert.True((await session.InitializeAsync()).IsSuccess);

        Assert.True(session.CaptureNow().IsSuccess);

        // No save queue was given to this session: if the capture tried to write,
        // it would fail with session.saves_not_configured instead of succeeding.
        Assert.Null(session.LastSave);
        Assert.Equal(SessionState.Running, session.State);
    }

    [Fact]
    public async Task ACaptureNowOfAStoppedSession_IsRefused()
    {
        var (session, _) = Coordinator();
        Assert.True((await session.InitializeAsync()).IsSuccess);
        Assert.True((await session.StopAsync()).IsSuccess);

        var capture = session.CaptureNow();

        Assert.True(capture.IsFailure);
        Assert.False(string.IsNullOrWhiteSpace(capture.Error?.Code));
    }

    /// <summary>
    /// The property the host hook leans on: a capture taken without writing restores
    /// into a second session, at the same instant and the same tick.
    /// </summary>
    [Fact]
    public async Task ACaptureNow_RestoresIntoASecondSession()
    {
        var (session, _) = Coordinator();
        Assert.True((await session.InitializeAsync()).IsSuccess);
        Assert.True(session.Update(TimeSpan.FromSeconds(3)).IsSuccess);

        var capture = session.CaptureNow();
        Assert.True(capture.IsSuccess, capture.Error?.Message);

        // The restored session must carry the capture's own identifier: a new one
        // would be refused with session.capture_mismatch, which is the point of
        // the identity check.
        var (restored, _) = Coordinator(capture.Value.SessionId);
        var reopened = await restored.InitializeRestoredAsync(capture.Value);

        Assert.True(reopened.IsSuccess, reopened.Error?.Message);
        Assert.Equal(capture.Value.SessionId, restored.Id);
        Assert.Equal(capture.Value.Instant, restored.Clock.CurrentInstant);
        Assert.Equal(capture.Value.LastCompletedTickIndex, restored.LastCompletedTickIndex);
    }

    [Fact]
    public async Task ACaptureNowTwice_GivesTheSameStateWhenNothingMoved()
    {
        var (session, _) = Coordinator();
        Assert.True((await session.InitializeAsync()).IsSuccess);
        Assert.True(session.Update(TimeSpan.FromSeconds(1)).IsSuccess);

        var first = session.CaptureNow();
        var second = session.CaptureNow();

        Assert.Equal(first.Value.Instant, second.Value.Instant);
        Assert.Equal(first.Value.LastCompletedTickIndex, second.Value.LastCompletedTickIndex);
    }
}
