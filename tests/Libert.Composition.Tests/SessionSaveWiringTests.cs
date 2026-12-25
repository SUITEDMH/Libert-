using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Persistence.Snapshots;
using Libert.Persistence.Sqlite;
using Libert.Simulation.Entities;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;

namespace Libert.Composition.Tests;

/// <summary>
/// What the host leans on when it decides to save by itself: the cadence, the
/// closing save, and what a refused closing save leaves behind. The explicit save
/// was already covered; these are the two paths a player never asks for and that
/// nobody was watching.
/// </summary>
public sealed class SessionSaveWiringTests
{
    /// <summary>Counts the calls and fails when told to, so a retry can be played.</summary>
    private sealed class CountingWriter : ISessionCaptureWriter
    {
        public int Calls { get; private set; }
        public bool Failing { get; set; }
        public List<SnapshotKind> Kinds { get; } = [];
        public List<SimulationInstant> Instants { get; } = [];

        public ValueTask<Result> WriteAsync(
            SessionCapture capture, CancellationToken cancellationToken)
        {
            Calls++;
            Kinds.Add(capture.Kind);
            Instants.Add(capture.Instant);
            return ValueTask.FromResult(Failing
                ? Result.Failure(new Error("test.writer_down", "disque plein.",
                    ErrorSeverity.Error))
                : Result.Success());
        }
    }

    private sealed class PassThroughSystem : ISimulationSystem
    {
        public SystemDescriptor Descriptor { get; } = new(
            ContentId.Parse("test.pass"), 1, SimulationPhase.ScheduledSystems,
            SystemPriority.Normal, SimulationDuration.Zero);

        public ValueTask<Result> InitializeAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult(Result.Success());

        public SystemExecutionResult Execute(in SimulationStepContext context)
            => SystemExecutionResult.Completed();

        public ValueTask<Result> StopAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult(Result.Success());
    }

    private static SessionCoordinator Coordinator(
        ISessionCaptureWriter writer, TimeSpan? interval)
    {
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(new PassThroughSystem()).IsSuccess);
        return new SessionCoordinator(
            SessionId.New(), scheduler,
            timeSource: new StoppedTimeSource(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 1000),
            saveOptions: new SessionSaveOptions(writer, interval));
    }

    private sealed class StoppedTimeSource : IMonotonicTimeSource
    {
        public long GetTimestamp() => 0;

        public TimeSpan GetElapsedTime(long startingTimestamp, long endingTimestamp)
            => TimeSpan.FromTicks(endingTimestamp - startingTimestamp);
    }

    /// <summary>
    /// Drains the save queue with a save of our own, which waits for the saves
    /// already requested. Without that, the cadence is only visible once the queue
    /// has run, and a count taken too early proves nothing.
    /// </summary>
    private static async Task DrainAsync(SessionCoordinator session)
        => Assert.True((await session.SaveAsync(SnapshotKind.Manual)).IsSuccess);

    private static int Automatic(CountingWriter writer)
        => writer.Kinds.Count(kind => kind == SnapshotKind.Automatic);

    /// <summary>
    /// The cadence: one automatic save per interval of playing time, not before,
    /// and the interval starts again after each one.
    /// </summary>
    [Fact]
    public async Task TheCadence_WritesOneAutomaticSavePerInterval()
    {
        var writer = new CountingWriter();
        var session = Coordinator(writer, TimeSpan.FromSeconds(5));
        Assert.True((await session.InitializeAsync()).IsSuccess);

        Assert.True(session.Update(TimeSpan.FromSeconds(2)).IsSuccess);
        await DrainAsync(session);
        Assert.Equal(0, Automatic(writer));

        Assert.True(session.Update(TimeSpan.FromSeconds(4)).IsSuccess);
        await DrainAsync(session);
        Assert.Equal(1, Automatic(writer));

        Assert.True(session.Update(TimeSpan.FromSeconds(2)).IsSuccess);
        await DrainAsync(session);
        Assert.Equal(1, Automatic(writer));

        Assert.True(session.Update(TimeSpan.FromSeconds(4)).IsSuccess);
        await DrainAsync(session);
        Assert.Equal(2, Automatic(writer));

        Assert.True((await session.StopAsync()).IsSuccess);
    }

    /// <summary>
    /// A very long frame does not write a burst: the queue holds one save at a
    /// time, and the interval restarts after it, so thirty seconds of catch-up
    /// produce one automatic save, not thirty.
    /// </summary>
    [Fact]
    public async Task ALongFrame_WritesOneSaveNotABurst()
    {
        var writer = new CountingWriter();
        var session = Coordinator(writer, TimeSpan.FromSeconds(1));
        Assert.True((await session.InitializeAsync()).IsSuccess);

        Assert.True(session.Update(TimeSpan.FromSeconds(30)).IsSuccess);
        await DrainAsync(session);

        Assert.Equal(1, Automatic(writer));
        Assert.True((await session.StopAsync()).IsSuccess);
    }

    /// <summary>
    /// Closing: the save is written, and only then is the session stopped. The
    /// capture is an automatic one, because nobody asked for it.
    /// </summary>
    [Fact]
    public async Task TheClosingSave_WritesThenStopsTheSession()
    {
        var writer = new CountingWriter();
        var session = Coordinator(writer, interval: null);
        Assert.True((await session.InitializeAsync()).IsSuccess);

        var stopped = await session.SaveAndStopAsync();

        Assert.True(stopped.IsSuccess, stopped.Error?.Message);
        Assert.Equal(1, writer.Calls);
        Assert.Equal(SnapshotKind.Automatic, writer.Kinds[0]);
        Assert.Equal(SessionState.Stopped, session.State);
    }

    /// <summary>
    /// A closing save that fails must not look like a stop: the session stays
    /// paused rather than stopped, so the host knows it can try again instead of
    /// leaving the player with a silent loss.
    /// </summary>
    [Fact]
    public async Task ARefusedClosingSave_LeavesTheSessionPausedNotStopped()
    {
        var writer = new CountingWriter { Failing = true };
        var session = Coordinator(writer, interval: null);
        Assert.True((await session.InitializeAsync()).IsSuccess);

        var refused = await session.SaveAndStopAsync();

        Assert.True(refused.IsFailure);
        Assert.Equal("test.writer_down", refused.Error?.Code);
        Assert.Equal(SessionState.Paused, session.State);
        Assert.True((await session.StopAsync()).IsSuccess);
    }

    /// <summary>
    /// And the retry works: the same session, once the disk answers again, saves
    /// and stops on the second attempt.
    /// </summary>
    [Fact]
    public async Task ASecondClosingSave_WorksOnceTheWriterAnswersAgain()
    {
        var writer = new CountingWriter { Failing = true };
        var session = Coordinator(writer, interval: null);
        Assert.True((await session.InitializeAsync()).IsSuccess);

        Assert.True((await session.SaveAndStopAsync()).IsFailure);

        writer.Failing = false;
        var second = await session.SaveAndStopAsync();

        Assert.True(second.IsSuccess, second.Error?.Message);
        Assert.Equal(2, writer.Calls);
        Assert.Equal(SessionState.Stopped, session.State);
    }

    /// <summary>
    /// A session created without save options keeps working and refuses a save by
    /// name, which is what the host shows when the database could not be opened.
    /// </summary>
    [Fact]
    public async Task ASessionWithoutSaveOptions_RefusesASaveWithoutBreaking()
    {
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(new PassThroughSystem()).IsSuccess);
        var session = new SessionCoordinator(
            SessionId.New(), scheduler, timeSource: new StoppedTimeSource());
        Assert.True((await session.InitializeAsync()).IsSuccess);

        var refused = await session.SaveAsync(SnapshotKind.Manual);

        Assert.True(refused.IsFailure);
        Assert.Equal("session.saves_not_configured", refused.Error?.Code);
        Assert.True(session.Update(TimeSpan.FromSeconds(1)).IsSuccess);
        Assert.True((await session.StopAsync()).IsSuccess);
    }

    /// <summary>
    /// The whole closing path through SQLite: what the host does when the window
    /// closes ends with a snapshot in the database, and that snapshot reads back
    /// as a capture the resume can use.
    /// </summary>
    [Fact]
    public async Task TheClosingSave_ThroughSqlite_LeavesAResumableCapture()
    {
        var folder = Path.Combine(Path.GetTempPath(),
            "Libert.SaveWiring", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "session.db");

        await using var store = new SqliteSessionSnapshotStore(path);
        Assert.True((await store.InitializeAsync()).IsSuccess);
        var writer = new SqliteSessionCaptureWriter(store, gameVersion: "test");

        var session = Coordinator(writer, TimeSpan.FromSeconds(5));
        Assert.True((await session.InitializeAsync()).IsSuccess);
        Assert.True(session.Update(TimeSpan.FromSeconds(2)).IsSuccess);

        Assert.True((await session.SaveAndStopAsync()).IsSuccess);

        var latest = await store.LoadLatestAsync(session.Id);
        Assert.True(latest.IsSuccess, latest.Error?.Message);
        Assert.NotNull(latest.Value);

        var capture = SqliteSessionCaptureWriter.ReadCapture(latest.Value!);
        Assert.True(capture.IsSuccess, capture.Error?.Message);
        Assert.Equal(session.Id, capture.Value.SessionId);
        Assert.Equal(SnapshotKind.Automatic, capture.Value.Kind);
        // The capture is taken before the stop, on purpose: the session is paused
        // at that moment, and a resume starts from a paused session.
        Assert.Equal(SessionState.Paused, capture.Value.State);
    }

    /// <summary>
    /// A stop does not add a save of its own and does not cancel one already
    /// written: the count of automatic saves is the count the cadence produced.
    /// </summary>
    [Fact]
    public async Task StoppingAfterCadenceSaves_LeavesExactlyTheSavesAccepted()
    {
        var writer = new CountingWriter();
        var session = Coordinator(writer, TimeSpan.FromSeconds(1));
        Assert.True((await session.InitializeAsync()).IsSuccess);

        for (var index = 0; index < 5; index++)
        {
            Assert.True(session.Update(TimeSpan.FromSeconds(2)).IsSuccess);
            await DrainAsync(session);
        }

        var automatic = Automatic(writer);
        Assert.True(automatic >= 1);

        Assert.True((await session.StopAsync()).IsSuccess);
        Assert.Equal(automatic, Automatic(writer));
    }
}
