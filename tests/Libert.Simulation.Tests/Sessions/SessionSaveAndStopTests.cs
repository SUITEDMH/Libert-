using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.Simulation.Tests.Scheduling;
using static Libert.Simulation.Tests.Sessions.SavingSession;

namespace Libert.Simulation.Tests.Sessions;

public sealed class SessionSaveAndStopTests
{
    [Fact]
    public async Task SaveAndStop_StopsTheSystemsOnlyOnceTheSaveIsConfirmed()
    {
        var session = await StartAsync();
        session.Play(4);
        var answer = session.Writer.BlockWrites();

        var stop = session.Coordinator.SaveAndStopAsync().AsTask();
        await session.Writer.WaitForCaptureAsync();

        Assert.Equal(SessionState.Paused, session.Coordinator.State);
        Assert.Equal("session.not_running", session.Coordinator.Update(TimeSpan.FromSeconds(1)).Error?.Code);
        Assert.Equal(0, session.System.StopCount);
        Assert.False(stop.IsCompleted);

        answer.SetResult(Result.Success());

        Assert.True((await stop.WaitAsync(Patience)).IsSuccess);
        Assert.Equal(SessionState.Stopped, session.Coordinator.State);
        Assert.Equal(1, session.System.StopCount);
        var capture = Assert.Single(session.Writer.Received);
        Assert.Equal(SnapshotKind.Automatic, capture.Kind);
        Assert.Equal(3, capture.LastCompletedTickIndex);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SaveAndStop_WithoutASave_KeepsTheGamePausedAndLetsTheHostChoose(bool isCancelled)
    {
        var session = await StartAsync();
        session.Play(1);
        using var cancellation = new CancellationTokenSource();
        session.Writer.OnWrite = async token =>
        {
            if (isCancelled)
                await cancellation.CancelAsync();
            token.ThrowIfCancellationRequested();
            return Result.Failure(FakeSystem.Error("test.disk_full"));
        };

        var stop = session.Coordinator.SaveAndStopAsync(cancellation.Token).AsTask();
        if (isCancelled)
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stop.WaitAsync(Patience));
        else
            Assert.Equal("test.disk_full", (await stop.WaitAsync(Patience)).Error?.Code);

        Assert.Equal(SessionState.Paused, session.Coordinator.State);
        Assert.Null(session.Coordinator.FailureReason);
        Assert.Equal(0, session.System.StopCount);

        Assert.True((await session.Coordinator.ResumeAsync()).IsSuccess);
        session.Play(1);
        Assert.Equal(2, session.System.Contexts.Count);

        Assert.True((await session.Coordinator.StopAsync()).IsSuccess);
        Assert.Equal(1, session.System.StopCount);
        Assert.Single(session.Writer.Received);
    }

    [Fact]
    public async Task SaveAndStop_OfAPausedSession_SavesIt()
    {
        var session = await StartAsync();
        Assert.True((await session.Coordinator.PauseAsync()).IsSuccess);

        Assert.True((await session.Coordinator.SaveAndStopAsync()).IsSuccess);

        Assert.Equal(SessionState.Stopped, session.Coordinator.State);
        Assert.Single(session.Writer.Received);
        Assert.Equal("session.invalid_state", (await session.Coordinator.SaveAndStopAsync()).Error?.Code);
    }

    [Fact]
    public async Task SaveAndStop_AskedByASystem_IsRefusedAndTheTickRunsToItsEnd()
    {
        var session = await StartAsync();
        ValueTask<Result> stop = default;
        session.OnTick = _ =>
        {
            stop = session.Coordinator.SaveAndStopAsync();
            return SystemExecutionResult.Completed();
        };

        session.Play(1);

        Assert.True(stop.IsCompleted);
        Assert.Equal("session.tick_in_progress", (await stop).Error?.Code);
        Assert.Equal(SessionState.Running, session.Coordinator.State);
        Assert.Empty(session.Writer.Received);
    }

    [Fact]
    public async Task Stop_WaitsForTheSavesAlreadyAsked()
    {
        var session = await StartAsync();
        var answer = session.Writer.BlockWrites();
        var saves = new[] { session.Coordinator.SaveAsync().AsTask(), session.Coordinator.SaveAsync().AsTask() };

        var stop = session.Coordinator.StopAsync().AsTask();
        await session.Writer.WaitForCaptureAsync();
        await Task.Delay(50);
        Assert.False(stop.IsCompleted);
        Assert.Equal(SessionState.Stopping, session.Coordinator.State);
        Assert.Equal("session.invalid_state", (await session.Coordinator.SaveAsync()).Error?.Code);

        answer.SetResult(Result.Success());

        Assert.True((await stop.WaitAsync(Patience)).IsSuccess);
        Assert.All(saves, save => Assert.True(save.IsCompletedSuccessfully && save.Result.IsSuccess));
        Assert.Equal(2, session.Writer.Received.Length);
    }
}
