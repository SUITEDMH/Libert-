using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Simulation.Sessions;
using Libert.Simulation.Tests.Scheduling;
using Libert.Simulation.Time;
using static Libert.Simulation.Tests.Sessions.SavingSession;

namespace Libert.Simulation.Tests.Sessions;

public sealed class SessionAutomaticSaveTests
{
    private static readonly TimeSpan TenSeconds = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task AutomaticSaves_FollowTheTimePlayedWhateverTheSpeed()
    {
        var session = await StartAsync(TenSeconds);
        session.Coordinator.SetSpeed(SimulationSpeed.Fast);

        session.Play(4);
        session.Play(5.9);
        Assert.True((await session.Coordinator.PauseAsync()).IsSuccess);
        Assert.True(session.Coordinator.Update(TenSeconds).IsFailure);
        Assert.True((await session.Coordinator.ResumeAsync()).IsSuccess);
        Assert.Empty(session.Writer.Received);

        session.Play(0.1);
        await session.Writer.WaitForCaptureAsync();
        session.Play(9.9);
        Assert.Single(session.Writer.Received);
        session.Play(0.1);
        await session.Writer.WaitForCaptureAsync();

        Assert.Equal([49, 99], session.Writer.Received.Select(capture => capture.LastCompletedTickIndex));
        Assert.All(session.Writer.Received, capture => Assert.Equal(SnapshotKind.Automatic, capture.Kind));
    }

    [Fact]
    public async Task AutomaticSave_WaitsForTheGameToProgress()
    {
        var session = await StartAsync(TenSeconds);
        session.Coordinator.SetSpeed(SimulationSpeed.Paused);
        for (var index = 0; index < 3; index++)
            Assert.True(session.Coordinator.Update(TimeSpan.MaxValue).IsSuccess);
        await Task.Delay(50);
        Assert.Empty(session.Writer.Received);

        session.Coordinator.SetSpeed(SimulationSpeed.Normal);
        session.Play(1);
        await session.Writer.WaitForCaptureAsync();

        session.Coordinator.SetSpeed(SimulationSpeed.Paused);
        session.Play(100);
        await Task.Delay(50);
        Assert.Single(session.Writer.Received);
    }

    [Fact]
    public async Task AutomaticSaves_DoNotPileUpWhenTheDiskIsSlow()
    {
        var session = await StartAsync(TenSeconds);
        var answer = session.Writer.BlockWrites();
        for (var index = 0; index < 5; index++)
            session.Play(10);

        await session.Writer.WaitForCaptureAsync();
        var last = session.Coordinator.SaveAsync().AsTask();
        answer.SetResult(Result.Success());
        Assert.True((await last.WaitAsync(Patience)).IsSuccess);
        session.Play(1);
        await session.Writer.WaitForCaptureAsync();
        await session.Writer.WaitForCaptureAsync();

        Assert.Equal([(SnapshotKind.Automatic, 9), (SnapshotKind.Manual, 49), (SnapshotKind.Automatic, 50)],
            session.Writer.Received.Select(capture => (capture.Kind, capture.LastCompletedTickIndex!.Value)));
    }

    [Fact]
    public async Task FailedAutomaticSave_IsVisibleOnTheSessionAndTriedAgainLater()
    {
        var session = await StartAsync(TenSeconds);
        session.Writer.OnWrite = _ => ValueTask.FromResult(Result.Failure(FakeSystem.Error("test.disk_full")));

        session.Play(10);
        await session.Writer.WaitForCaptureAsync();
        Assert.True(SpinWait.SpinUntil(() => session.Coordinator.LastSave is not null, Patience));

        Assert.Equal("test.disk_full", session.Coordinator.LastSave?.Failure?.Code);
        Assert.Equal(SessionState.Running, session.Coordinator.State);

        session.Play(9);
        Assert.Single(session.Writer.Received);
        session.Play(1);
        await session.Writer.WaitForCaptureAsync();
    }

    [Fact]
    public async Task WithoutInterval_NothingIsSavedAutomatically()
    {
        var session = await StartAsync(automaticInterval: null);
        for (var index = 0; index < 100; index++)
            session.Play(100);

        await Task.Delay(50);
        Assert.Empty(session.Writer.Received);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Options_RejectAnIntervalThatIsNotPositive(int seconds)
        => Assert.Throws<ArgumentOutOfRangeException>(
            () => new SessionSaveOptions(new FakeCaptureWriter(), TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void Options_RequireAWriter()
        => Assert.Throws<ArgumentNullException>(() => new SessionSaveOptions(null!, null));
}
