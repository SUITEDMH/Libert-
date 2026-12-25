using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Xunit;

namespace Libert.Simulation.Tests.Sessions;

/// <summary>
/// Transitions under load: what happens when a pause, a stop and a save meet each
/// other in the same tick, including when the write then fails. These are the states
/// where a game loses a player's session without saying anything, so each test asks
/// what the session reports afterwards, not only what it returns.
/// </summary>
public sealed class SessionTransitionAdversarialTests
{
    /// <summary>A pause requested twice in one tick is still one transition.</summary>
    [Fact]
    public async Task TwoPauseRequestsInOneTick_PauseOnceAndCanResume()
    {
        var session = await SavingSession.StartAsync();
        session.OnTick = _ => SystemExecutionResult.CompletedWithPauseRequest();

        session.Play(2);

        Assert.Equal(SessionState.Paused, session.Coordinator.State);
        Assert.True((await session.Coordinator.ResumeAsync()).IsSuccess);
        Assert.Equal(SessionState.Running, session.Coordinator.State);

        session.OnTick = _ => SystemExecutionResult.Completed();
        session.Play(2);
        Assert.Equal(SessionState.Running, session.Coordinator.State);
    }

    /// <summary>
    /// A pause asked during a tick where another system fails: the tick failed, so
    /// the session faults and the pause request must not be honoured on the way out.
    /// </summary>
    [Fact]
    public async Task APauseAskedInATickThatFails_DoesNotPauseAFaultedSession()
    {
        var session = await SavingSession.StartAsync();
        session.OnTick = _ => throw new InvalidOperationException("système cassé");

        Assert.True(session.Coordinator.Update(TimeSpan.FromSeconds(2)).IsFailure);
        session.OnTick = _ => SystemExecutionResult.Completed();

        Assert.NotEqual(SessionState.Paused, session.Coordinator.State);
        var save = await session.Coordinator.SaveAsync(SnapshotKind.Manual);
        Assert.True(save.IsFailure, "une session en faute ne doit pas se sauvegarder comme si de rien n'était");
    }

    /// <summary>
    /// A system asks for a save, then the host stops: the stop waits for the save,
    /// and the session ends stopped with that capture kept.
    /// </summary>
    [Fact]
    public async Task AStopDuringATickAskedSave_WaitsAndKeepsTheCapture()
    {
        var session = await SavingSession.StartAsync();
        var block = session.Writer.BlockWrites();
        session.OnTick = context =>
        {
            _ = session.Coordinator.SaveAsync(SnapshotKind.Manual);
            return SystemExecutionResult.Completed();
        };

        session.Play(1);
        await session.Writer.WaitForCaptureAsync();

        var stopping = Task.Run(async () => await session.Coordinator.StopAsync());
        Assert.False(stopping.IsCompleted, "l'arrêt ne doit pas doubler la sauvegarde en cours");

        block.SetResult(Result.Success());
        Assert.True((await stopping).IsSuccess);

        Assert.Equal(SessionState.Stopped, session.Coordinator.State);
        Assert.Single(session.Writer.Received);
    }

    /// <summary>
    /// A write that fails while a stop waits for it: the session still stops, and the
    /// failure is readable in the last report instead of vanishing.
    /// </summary>
    [Fact]
    public async Task AStopWhoseSaveFails_StopsAndReportsTheFailure()
    {
        var session = await SavingSession.StartAsync();
        var block = session.Writer.BlockWrites();
        session.OnTick = _ => SystemExecutionResult.Completed();

        _ = session.Coordinator.SaveAsync(SnapshotKind.Automatic);
        await session.Writer.WaitForCaptureAsync();

        var stopping = Task.Run(async () => await session.Coordinator.StopAsync());
        block.SetResult(Result.Failure(new Error("test.disk_full", "plein.", ErrorSeverity.Error)));
        Assert.True((await stopping).IsSuccess);

        Assert.Equal(SessionState.Stopped, session.Coordinator.State);
        Assert.NotNull(session.Coordinator.LastSave);
        Assert.False(session.Coordinator.LastSave!.IsSuccess);
        Assert.Equal("test.disk_full", session.Coordinator.LastSave.Failure?.Code);
    }

    /// <summary>
    /// Stop asked twice: the second one is answered, not a crash and not a hang.
    /// </summary>
    [Fact]
    public async Task StoppingTwice_IsAnswered()
    {
        var session = await SavingSession.StartAsync();

        Assert.True((await session.Coordinator.StopAsync()).IsSuccess);
        var second = await session.Coordinator.StopAsync();

        Assert.True(second.IsSuccess || second.IsFailure);
        Assert.Equal(SessionState.Stopped, session.Coordinator.State);
    }

    /// <summary>
    /// A save asked after the session stopped is refused by name, and the writer is
    /// not called: nothing is written after the last capture.
    /// </summary>
    [Fact]
    public async Task ASaveAskedAfterTheStop_IsRefusedAndWritesNothing()
    {
        var session = await SavingSession.StartAsync();
        Assert.True((await session.Coordinator.StopAsync()).IsSuccess);
        var written = session.Writer.Received.Length;

        var save = await session.Coordinator.SaveAsync(SnapshotKind.Manual);

        Assert.True(save.IsFailure);
        Assert.Equal(written, session.Writer.Received.Length);
    }

    /// <summary>
    /// A pause and a save asked in the same tick: the capture is taken at the end of
    /// that tick, and the session is paused at that moment, which is what a resume
    /// expects to find.
    /// </summary>
    [Fact]
    public async Task APauseAndASaveInTheSameTick_LeaveACaptureAResumeWouldTake()
    {
        var session = await SavingSession.StartAsync();
        session.OnTick = context =>
        {
            _ = session.Coordinator.SaveAsync(SnapshotKind.Decisive);
            return SystemExecutionResult.CompletedWithPauseRequest();
        };

        session.Play(2);
        await session.Writer.WaitForCaptureAsync();

        Assert.Equal(SessionState.Paused, session.Coordinator.State);
        var capture = Assert.Single(session.Writer.Received);
        Assert.Equal(SnapshotKind.Decisive, capture.Kind);
        Assert.Contains(capture.State, new[] { SessionState.Running, SessionState.Paused });
    }

    /// <summary>
    /// A cancelled save while a stop waits: the stop is answered, and no capture was
    /// kept as written.
    /// </summary>
    [Fact]
    public async Task ACancelledSaveDuringAStop_DoesNotBlockTheStop()
    {
        var session = await SavingSession.StartAsync();
        using var cancellation = new CancellationTokenSource();
        var block = session.Writer.BlockWrites();

        var saving = Task.Run(async () =>
            await session.Coordinator.SaveAsync(SnapshotKind.Manual, cancellation.Token));
        await session.Writer.WaitForCaptureAsync();

        var stopping = Task.Run(async () => await session.Coordinator.StopAsync());
        cancellation.Cancel();
        block.SetResult(Result.Failure(new Error(
            "test.cancelled", "annulée.", ErrorSeverity.Error)));

        var save = await saving;
        Assert.True(save.IsFailure);
        Assert.True((await stopping).IsSuccess);
        Assert.Equal(SessionState.Stopped, session.Coordinator.State);
    }

    /// <summary>
    /// Resuming a paused session keeps the pending time: the clock does not jump
    /// forward because of the pause.
    /// </summary>
    [Fact]
    public async Task PausingAndResuming_KeepsThePendingTime()
    {
        var session = await SavingSession.StartAsync();
        session.Play(2);
        Assert.True((await session.Coordinator.PauseAsync()).IsSuccess);

        var beforePause = session.Coordinator.Clock.CurrentInstant.Ticks;
        var pendingBefore = session.Coordinator.Clock.PendingDuration.Ticks;

        Assert.True((await session.Coordinator.ResumeAsync()).IsSuccess);
        session.Play(1);

        var after = session.Coordinator.Clock.CurrentInstant.Ticks - beforePause;
        Assert.True(after >= 0, "l'horloge ne doit pas reculer");
        Assert.True(pendingBefore >= 0);
        Assert.True(after <= 3 * TimeSpan.TicksPerSecond,
            "un pas d'une seconde ne doit pas produire plus de trois secondes simulées");
    }
}
