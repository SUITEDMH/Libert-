using System.Collections.Immutable;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.Simulation.Tests.Scheduling;
using Libert.Simulation.Time;
using static Libert.Simulation.Tests.Sessions.SavingSession;

namespace Libert.Simulation.Tests.Sessions;

public sealed class SessionSaveTests
{
    [Fact]
    public async Task Save_CapturesTheSessionAsItIsBetweenTwoTicks()
    {
        var session = await StartAsync();
        session.Play(2.5);
        session.Coordinator.SetSpeed(SimulationSpeed.Quarter);
        Assert.True(session.Coordinator.Update(TimeSpan.FromTicks(1)).IsSuccess);

        var save = session.Coordinator.SaveAsync(SnapshotKind.Decisive);
        session.Play(100);

        Assert.True((await save).IsSuccess);
        var actual = Assert.Single(session.Writer.Received);
        Assert.Equal(
            new SessionCapture(session.Coordinator.Id, SnapshotKind.Decisive, SessionState.Running,
                Seconds(2), LastCompletedTickIndex: 1, SimulationClock.DefaultStep, SimulationSpeed.Quarter,
                new SimulationDuration(TimeSpan.TicksPerSecond / 2), PendingFractionalTicks: 0.25m),
            actual with { Systems = ImmutableArray<SystemStateCapture>.Empty });
        // The lifecycle travels with the state: a capture says whether the
        // system was alive when it was taken.
        Assert.Equal(
            new SystemStateCapture[]
            {
                new(ContentId.Parse("test.first"), 1, null, null, Seconds(2))
                {
                    Lifecycle = SystemLifecycleState.Active
                }
            },
            actual.Systems);
    }

    [Fact]
    public async Task LastCompletedTickIndex_IsKnownFromTheFirstTickOn()
    {
        var session = await StartAsync();
        Assert.Null(session.Coordinator.LastCompletedTickIndex);
        Assert.True((await session.Coordinator.SaveAsync()).IsSuccess);

        session.Play(1);
        Assert.Equal(0, session.Coordinator.LastCompletedTickIndex);
        session.Play(3);
        Assert.Equal(3, session.Coordinator.LastCompletedTickIndex);
        Assert.True((await session.Coordinator.SaveAsync()).IsSuccess);

        Assert.Equal([null, 3], session.Writer.Received.Select(capture => capture.LastCompletedTickIndex));
        Assert.All(session.Writer.Received, capture => Assert.Equal(SnapshotKind.Manual, capture.Kind));
    }

    [Fact]
    public async Task Save_AskedDuringATick_CapturesTheEndOfThatTick()
    {
        var session = await StartAsync();
        ValueTask<Result> save = default;
        var wasFinishedDuringTheTick = true;
        session.OnTick = context =>
        {
            if (context.TickIndex == 1)
            {
                save = session.Coordinator.SaveAsync();
                wasFinishedDuringTheTick = save.IsCompleted;
            }
            return SystemExecutionResult.Completed();
        };

        session.Play(5);

        Assert.False(wasFinishedDuringTheTick);
        Assert.True((await save).IsSuccess);
        var capture = Assert.Single(session.Writer.Received);
        Assert.Equal(1, capture.LastCompletedTickIndex);
        Assert.Equal(Seconds(2), capture.Instant);
        Assert.Equal(3 * TimeSpan.TicksPerSecond, capture.PendingDuration.Ticks);
        Assert.Equal(5, session.System.Contexts.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Save_AskedDuringATickThatFails_IsRefusedAndNothingIsWritten(bool throws)
    {
        var session = await StartAsync();
        session.Play(1);
        ValueTask<Result> save = default;
        session.OnTick = _ =>
        {
            save = session.Coordinator.SaveAsync();
            return throws
                ? throw new InvalidOperationException("Broken tick.")
                : SystemExecutionResult.Failed(FakeSystem.Error("test.broken"));
        };

        Assert.True(session.Coordinator.Update(TimeSpan.FromSeconds(3)).IsFailure);

        Assert.Equal("session.invalid_state", (await save.AsTask().WaitAsync(Patience)).Error?.Code);
        Assert.Equal("session.invalid_state", (await session.Coordinator.SaveAsync()).Error?.Code);
        Assert.Equal("session.invalid_state", (await session.Coordinator.SaveAndStopAsync()).Error?.Code);
        Assert.Equal(SessionState.Faulted, session.Coordinator.State);
        Assert.Equal(0, session.Coordinator.LastCompletedTickIndex);
        Assert.Empty(session.Writer.Received);
        Assert.Null(session.Coordinator.LastSave);
    }

    [Fact]
    public async Task Save_AskedDuringATick_IsWrittenEvenIfTheNextTickFails()
    {
        var session = await StartAsync();
        ValueTask<Result> save = default;
        session.OnTick = context =>
        {
            if (context.TickIndex == 1)
                return SystemExecutionResult.Failed(FakeSystem.Error("test.broken"));

            save = session.Coordinator.SaveAsync();
            return SystemExecutionResult.Completed();
        };

        Assert.True(session.Coordinator.Update(TimeSpan.FromSeconds(3)).IsFailure);

        Assert.True((await save).IsSuccess);
        Assert.Equal(0, Assert.Single(session.Writer.Received).LastCompletedTickIndex);
    }

    [Fact]
    public async Task WhatFollowsASaveRefusedAfterATick_RunsOutsideThatTick()
    {
        var session = await StartAsync();
        Task<Task<Result>>? stop = null;
        session.OnTick = _ =>
        {
            stop = session.Coordinator.SaveAsync().AsTask().ContinueWith(
                _ => session.Coordinator.StopAsync().AsTask(),
                CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return SystemExecutionResult.Failed(FakeSystem.Error("test.broken"));
        };

        Assert.True(session.Coordinator.Update(TimeSpan.FromSeconds(1)).IsFailure);

        Assert.True((await stop!.Unwrap().WaitAsync(Patience)).IsSuccess);
        Assert.Equal(SessionState.Stopped, session.Coordinator.State);
    }

    [Fact]
    public async Task Save_IsPossibleDuringAPauseButNotBeforeTheStartNorAfterTheStop()
    {
        var writer = new FakeCaptureWriter();
        var coordinator = new SessionCoordinator(SessionId.New(), new SimulationScheduler(),
            saveOptions: new SessionSaveOptions(writer, automaticInterval: null));

        Assert.Equal("session.invalid_state", (await coordinator.SaveAsync()).Error?.Code);
        Assert.True((await coordinator.InitializeAsync()).IsSuccess);
        Assert.True((await coordinator.PauseAsync()).IsSuccess);
        Assert.True((await coordinator.SaveAsync()).IsSuccess);
        Assert.True((await coordinator.StopAsync()).IsSuccess);
        Assert.Equal("session.invalid_state", (await coordinator.SaveAsync()).Error?.Code);

        Assert.Equal(SessionState.Paused, Assert.Single(writer.Received).State);
    }

    [Fact]
    public async Task Save_IsConfirmedOnlyOnceWrittenAndTheGameGoesOnMeanwhile()
    {
        var session = await StartAsync();
        var answer = session.Writer.BlockWrites();

        var save = session.Coordinator.SaveAsync().AsTask();
        await session.Writer.WaitForCaptureAsync();
        session.Play(3);

        Assert.Equal(3, session.System.Contexts.Count);
        Assert.False(save.IsCompleted);
        Assert.Null(session.Coordinator.LastSave);

        session.Now = TimeSpan.FromSeconds(7);
        answer.SetResult(Result.Success());

        Assert.True((await save.WaitAsync(Patience)).IsSuccess);
        Assert.Equal(
            new SessionSaveReport(SnapshotKind.Manual, SimulationInstant.Zero, TimeSpan.FromSeconds(7), Failure: null),
            session.Coordinator.LastSave);
        Assert.True(session.Coordinator.LastSave!.IsSuccess);
    }

    [Theory]
    [InlineData("test.disk_full")]
    [InlineData("session.save_exception")]
    [InlineData("session.save_not_confirmed")]
    public async Task FailedSave_IsReportedAndLeavesTheSessionRunning(string expectedCode)
    {
        var session = await StartAsync();
        session.Writer.OnWrite = _ => expectedCode switch
        {
            "test.disk_full" => ValueTask.FromResult(Result.Failure(FakeSystem.Error(expectedCode))),
            "session.save_exception" => throw new IOException("Disk removed."),
            _ => default
        };

        var result = await session.Coordinator.SaveAsync();

        Assert.True(result.IsFailure);
        Assert.Equal(expectedCode, result.Error?.Code);
        Assert.Equal(result.Error, session.Coordinator.LastSave?.Failure);
        Assert.False(session.Coordinator.LastSave!.IsSuccess);
        Assert.Equal(SessionState.Running, session.Coordinator.State);
        Assert.Null(session.Coordinator.FailureReason);

        session.Writer.OnWrite = _ => ValueTask.FromResult(Result.Success());
        session.Play(1);
        Assert.True((await session.Coordinator.SaveAsync()).IsSuccess);
        Assert.True(session.Coordinator.LastSave.IsSuccess);
    }

    [Fact]
    public async Task Saves_AreWrittenOneAtATimeInTheOrderOfTheirCapture()
    {
        var session = await StartAsync();
        var answer = session.Writer.BlockWrites();
        var saves = new List<Task<Result>>();
        for (var index = 0; index < 5; index++)
        {
            session.Play(1);
            saves.Add(session.Coordinator.SaveAsync().AsTask());
        }

        await session.Writer.WaitForCaptureAsync();
        await Task.Delay(50);
        Assert.Single(session.Writer.Received);

        answer.SetResult(Result.Success());
        Assert.All(await Task.WhenAll(saves).WaitAsync(Patience), result => Assert.True(result.IsSuccess));
        Assert.Equal([0, 1, 2, 3, 4], session.Writer.Received.Select(capture => capture.LastCompletedTickIndex));
    }

    [Fact]
    public async Task CancelledSave_IsNotWrittenAndDoesNotHoldBackTheNextOne()
    {
        var session = await StartAsync();
        var answer = session.Writer.BlockWrites();
        using var cancellation = new CancellationTokenSource();
        var saves = new List<Task<Result>>();
        foreach (var token in new[] { CancellationToken.None, cancellation.Token, CancellationToken.None })
        {
            session.Play(1);
            saves.Add(session.Coordinator.SaveAsync(cancellationToken: token).AsTask());
        }

        await cancellation.CancelAsync();
        answer.SetResult(Result.Success());

        Assert.True((await saves[0].WaitAsync(Patience)).IsSuccess);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => saves[1].WaitAsync(Patience));
        Assert.True((await saves[2].WaitAsync(Patience)).IsSuccess);
        Assert.Equal([0, 2], session.Writer.Received.Select(capture => capture.LastCompletedTickIndex));
        Assert.Equal(Seconds(3), session.Coordinator.LastSave?.Instant);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancellationDuringTheWrite_IsAFailureUnlessTheCallerAskedForIt(bool isAsked)
    {
        var session = await StartAsync();
        using var cancellation = new CancellationTokenSource();
        session.Writer.OnWrite = async token =>
        {
            if (!isAsked)
                throw new OperationCanceledException("The writer gave up.");

            await cancellation.CancelAsync();
            token.ThrowIfCancellationRequested();
            return Result.Success();
        };

        var save = session.Coordinator.SaveAsync(cancellationToken: cancellation.Token).AsTask();

        if (isAsked)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => save.WaitAsync(Patience));
            Assert.Null(session.Coordinator.LastSave);
        }
        else
        {
            Assert.Equal("session.save_exception", (await save.WaitAsync(Patience)).Error?.Code);
            Assert.NotNull(session.Coordinator.LastSave);
        }
    }

    [Fact]
    public async Task Saves_AskedByOtherThreadsDuringTheGame_NeverSeeATickInProgress()
    {
        var session = await StartAsync();
        using var start = new Barrier(5);
        var savers = Enumerable.Range(0, 4).Select(_ => Task.Factory.StartNew(async () =>
        {
            start.SignalAndWait();
            for (var index = 0; index < 100; index++)
                Assert.True((await session.Coordinator.SaveAsync()).IsSuccess);
        }, TaskCreationOptions.LongRunning).Unwrap()).ToArray();

        start.SignalAndWait();
        var game = Task.Run(() =>
        {
            while (savers.Any(saver => !saver.IsCompleted))
                session.Play(3);
        });
        await Task.WhenAll([.. savers, game]).WaitAsync(Patience);

        var captures = session.Writer.Received;
        Assert.Equal(400, captures.Length);
        Assert.All(captures, capture => Assert.Equal(
            ((capture.LastCompletedTickIndex ?? -1) + 1) * capture.Step.Ticks, capture.Instant.Ticks));
        Assert.Equal(captures.OrderBy(capture => capture.Instant.Ticks), captures);
    }

    [Fact]
    public async Task WithoutSaveOptions_SavesAreRefusedAndTheSessionGoesOn()
    {
        var coordinator = new SessionCoordinator(SessionId.New(), new SimulationScheduler());
        Assert.True((await coordinator.InitializeAsync()).IsSuccess);

        Assert.Equal("session.saves_not_configured", (await coordinator.SaveAsync()).Error?.Code);
        Assert.Equal("session.saves_not_configured", (await coordinator.SaveAndStopAsync()).Error?.Code);
        Assert.Equal(SessionState.Running, coordinator.State);
        Assert.Null(coordinator.LastSave);
    }

    [Fact]
    public async Task Save_RejectsAnUnknownKind()
    {
        var session = await StartAsync();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            async () => await session.Coordinator.SaveAsync((SnapshotKind)99));
    }

    private static SimulationInstant Seconds(long count) => new(count * TimeSpan.TicksPerSecond);
}
