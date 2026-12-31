using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;

namespace Libert.Simulation.Tests.Time;

public sealed class SimulationLoopTests
{
    [Fact]
    public void Update_ExecutesFixedTicksAndProvidesMonotonicContexts()
    {
        var sessionId = SessionId.New();
        var clock = new SimulationClock();
        var loop = new SimulationLoop(sessionId, clock, timeSource: new FakeMonotonicTimeSource());
        var contexts = new List<SimulationStepContext>();

        var result = loop.Update(TimeSpan.FromSeconds(3),
            context =>
            {
                contexts.Add(context);
                return Result.Success();
            });

        Assert.True(result.IsSuccess);
        Assert.Equal(3, result.Value.TicksExecuted);
        Assert.False(result.Value.IsBehind);
        Assert.Equal(3, loop.NextTickIndex);
        Assert.Equal(3 * TimeSpan.TicksPerSecond, clock.CurrentInstant.Ticks);
        Assert.Collection(contexts,
            first =>
            {
                Assert.Equal(sessionId, first.SessionId);
                Assert.Equal(0, first.TickIndex);
                Assert.Equal(0, first.Instant.Ticks);
                Assert.Equal(TimeSpan.TicksPerSecond, first.Delta.Ticks);
            },
            second =>
            {
                Assert.Equal(1, second.TickIndex);
                Assert.Equal(TimeSpan.TicksPerSecond, second.Instant.Ticks);
            },
            third =>
            {
                Assert.Equal(2, third.TickIndex);
                Assert.Equal(2 * TimeSpan.TicksPerSecond, third.Instant.Ticks);
            });
    }

    [Fact]
    public void Update_TickLimitPreservesBacklogForLaterUpdates()
    {
        var clock = new SimulationClock();
        var loop = new SimulationLoop(
            SessionId.New(),
            clock,
            new SimulationLoopOptions(maxTicksPerUpdate: 2),
            new FakeMonotonicTimeSource());

        var first = loop.Update(TimeSpan.FromSeconds(5), _ => Result.Success());

        Assert.True(first.IsSuccess);
        Assert.Equal(2, first.Value.TicksExecuted);
        Assert.True(first.Value.TickLimitReached);
        Assert.True(first.Value.IsBehind);
        Assert.Equal(3 * TimeSpan.TicksPerSecond, first.Value.PendingDuration.Ticks);

        var second = loop.Update(TimeSpan.Zero, _ => Result.Success());

        Assert.True(second.IsSuccess);
        Assert.Equal(2, second.Value.TicksExecuted);
        Assert.True(second.Value.IsBehind);
        Assert.Equal(TimeSpan.TicksPerSecond, second.Value.PendingDuration.Ticks);
        Assert.Equal(4, loop.NextTickIndex);
        Assert.Equal(4 * TimeSpan.TicksPerSecond, clock.CurrentInstant.Ticks);

        var third = loop.Update(TimeSpan.Zero, _ => Result.Success());

        Assert.True(third.IsSuccess);
        Assert.Equal(1, third.Value.TicksExecuted);
        Assert.False(third.Value.TickLimitReached);
        Assert.False(third.Value.IsBehind);
        Assert.Equal(SimulationDuration.Zero, third.Value.PendingDuration);
        Assert.Equal(5, loop.NextTickIndex);
        Assert.Equal(5 * TimeSpan.TicksPerSecond, clock.CurrentInstant.Ticks);
    }

    [Fact]
    public void Update_ZeroSpeedPreservesBacklogWithoutExecutingTicks()
    {
        var clock = new SimulationClock();
        var loop = new SimulationLoop(
            SessionId.New(),
            clock,
            new SimulationLoopOptions(maxTicksPerUpdate: 1),
            new FakeMonotonicTimeSource());

        var first = loop.Update(TimeSpan.FromSeconds(2), _ => Result.Success());
        Assert.True(first.IsSuccess);
        Assert.Equal(1, first.Value.TicksExecuted);
        Assert.True(first.Value.IsBehind);

        clock.SetSpeed(SimulationSpeed.Paused);
        var paused = loop.Update(TimeSpan.FromSeconds(10), _ => Result.Success());

        Assert.True(paused.IsSuccess);
        Assert.Equal(0, paused.Value.TicksExecuted);
        Assert.True(paused.Value.IsBehind);
        Assert.Equal(TimeSpan.TicksPerSecond, paused.Value.PendingDuration.Ticks);

        clock.SetSpeed(SimulationSpeed.Normal);
        var resumed = loop.Update(TimeSpan.Zero, _ => Result.Success());

        Assert.True(resumed.IsSuccess);
        Assert.Equal(1, resumed.Value.TicksExecuted);
        Assert.False(resumed.Value.IsBehind);
    }

    [Fact]
    public void Update_TimeBudgetStopsFurtherTicksWithoutDroppingBacklog()
    {
        var timeSource = new FakeMonotonicTimeSource();
        var clock = new SimulationClock();
        var loop = new SimulationLoop(
            SessionId.New(),
            clock,
            new SimulationLoopOptions(
                maxTicksPerUpdate: 10,
                maxUpdateDuration: TimeSpan.FromMilliseconds(10)),
            timeSource);

        var result = loop.Update(TimeSpan.FromSeconds(5), _ =>
        {
            timeSource.Advance(TimeSpan.FromMilliseconds(6));
            return Result.Success();
        });

        Assert.True(result.IsSuccess);
        Assert.Equal(2, result.Value.TicksExecuted);
        Assert.True(result.Value.TimeBudgetReached);
        Assert.True(result.Value.IsBehind);
        Assert.Equal(3 * TimeSpan.TicksPerSecond, result.Value.PendingDuration.Ticks);
    }

    [Fact]
    public void Update_ReportsTimeBudgetOverrunEvenWhenNoBacklogRemains()
    {
        var timeSource = new FakeMonotonicTimeSource();
        var loop = new SimulationLoop(
            SessionId.New(),
            new SimulationClock(),
            new SimulationLoopOptions(
                maxTicksPerUpdate: 10,
                maxUpdateDuration: TimeSpan.FromMilliseconds(10)),
            timeSource);

        var result = loop.Update(TimeSpan.FromSeconds(1), _ =>
        {
            timeSource.Advance(TimeSpan.FromMilliseconds(12));
            return Result.Success();
        });

        Assert.True(result.IsSuccess);
        Assert.Equal(1, result.Value.TicksExecuted);
        Assert.False(result.Value.IsBehind);
        Assert.True(result.Value.TimeBudgetReached);
        Assert.Equal(TimeSpan.FromMilliseconds(12), result.Value.ElapsedUpdateDuration);
    }

    [Fact]
    public void Update_MeasuresSpeedAgainstHostTimeAndNotComputingTime()
    {
        var timeSource = new FakeMonotonicTimeSource();
        var loop = new SimulationLoop(
            SessionId.New(),
            new SimulationClock(),
            new SimulationLoopOptions(
                maxTicksPerUpdate: 10,
                maxUpdateDuration: TimeSpan.FromMilliseconds(100)),
            timeSource);

        var result = loop.Update(TimeSpan.FromSeconds(2), _ =>
        {
            timeSource.Advance(TimeSpan.FromMilliseconds(10));
            return Result.Success();
        });

        Assert.True(result.IsSuccess);
        Assert.Equal(SimulationSpeed.Normal, result.Value.RequestedSpeed);
        Assert.Equal(1m, result.Value.EffectiveSpeedFactor);
    }

    [Theory]
    [InlineData(0.25)]
    [InlineData(1.0)]
    [InlineData(5.0)]
    [InlineData(100.0)]
    public void Update_ReportsTheRequestedSpeedWhileTheLoopKeepsUp(double factor)
    {
        var speed = new SimulationSpeed((decimal)factor);
        var loop = new SimulationLoop(SessionId.New(), new SimulationClock(initialSpeed: speed),
            timeSource: new FakeMonotonicTimeSource());

        for (var frame = 0; frame < 300; frame++)
        {
            var result = loop.Update(TimeSpan.FromMilliseconds(16), _ => Result.Success());

            Assert.False(result.Value.IsBehind);
            Assert.Equal(speed.Factor, result.Value.EffectiveSpeedFactor);
        }
    }

    [Fact]
    public void Update_ReportsTheSpeedReallyReachedWhenTheLoopIsBehind()
    {
        // One tick of 1 s per frame of 20 ms: 50 simulated seconds per second at most.
        var loop = new SimulationLoop(SessionId.New(),
            new SimulationClock(initialSpeed: SimulationSpeed.Accelerated),
            new SimulationLoopOptions(maxTicksPerUpdate: 1),
            new FakeMonotonicTimeSource());

        SimulationLoopUpdateResult last = default;
        for (var frame = 0; frame < 100; frame++)
            last = loop.Update(TimeSpan.FromMilliseconds(20), _ => Result.Success()).Value;

        Assert.True(last.IsBehind);
        Assert.Equal(SimulationSpeed.Accelerated, last.RequestedSpeed);
        Assert.Equal(50m, last.EffectiveSpeedFactor);
    }

    [Fact]
    public void Update_AveragesTheSpeedOverMoreThanTheLastFrames()
    {
        var loop = new SimulationLoop(SessionId.New(),
            new SimulationClock(initialSpeed: SimulationSpeed.Accelerated),
            new SimulationLoopOptions(maxTicksPerUpdate: 1),
            new FakeMonotonicTimeSource());
        for (var frame = 0; frame < 100; frame++)
            loop.Update(TimeSpan.FromMilliseconds(20), _ => Result.Success());

        var stalled = loop.Update(TimeSpan.FromMilliseconds(20), _ => Result.Success(), () => false).Value;

        // One frame without a tick must not halve a speed of 50.
        Assert.InRange(stalled.EffectiveSpeedFactor!.Value, 47m, 49.9m);
    }

    [Fact]
    public void Update_NeverReportsMoreThanWhatWasSimulatedWhenTicksAreLate()
    {
        var loop = new SimulationLoop(SessionId.New(), new SimulationClock(),
            new SimulationLoopOptions(maxTicksPerUpdate: 2),
            new FakeMonotonicTimeSource());

        var late = loop.Update(TimeSpan.FromSeconds(5), _ => Result.Success()).Value;
        var stalled = loop.Update(TimeSpan.FromSeconds(5), _ => Result.Success(), () => false).Value;

        Assert.Equal(0.4m, late.EffectiveSpeedFactor);
        Assert.Equal(0m, stalled.EffectiveSpeedFactor);
    }

    [Fact]
    public void Update_MeasuresANewSpeedWithoutMixingItWithTheOldOne()
    {
        var clock = new SimulationClock();
        var loop = new SimulationLoop(SessionId.New(), clock, timeSource: new FakeMonotonicTimeSource());
        for (var frame = 0; frame < 100; frame++)
            loop.Update(TimeSpan.FromMilliseconds(16), _ => Result.Success());

        clock.SetSpeed(SimulationSpeed.Accelerated);
        var result = loop.Update(TimeSpan.FromMilliseconds(16), _ => Result.Success());

        Assert.Equal(100m, result.Value.EffectiveSpeedFactor);
    }

    [Fact]
    public void Update_ReportsNoSpeedBeforeAnyHostTime()
    {
        var loop = new SimulationLoop(SessionId.New(), new SimulationClock(),
            timeSource: new FakeMonotonicTimeSource());

        var result = loop.Update(TimeSpan.Zero, _ => Result.Success());

        Assert.Null(result.Value.EffectiveSpeedFactor);
    }

    [Fact]
    public void Update_FailedTickDoesNotAdvanceClockOrTickIndex()
    {
        var clock = new SimulationClock();
        var loop = new SimulationLoop(SessionId.New(), clock, timeSource: new FakeMonotonicTimeSource());
        var failure = new Error(
            "test.tick_failure", "Tick failed.", ErrorSeverity.Critical);

        var result = loop.Update(TimeSpan.FromSeconds(2),
            _ => Result.Failure(failure));

        Assert.True(result.IsFailure);
        Assert.Equal(failure, result.Error);
        Assert.Equal(SimulationInstant.Zero, clock.CurrentInstant);
        Assert.Equal(2 * TimeSpan.TicksPerSecond, clock.PendingDuration.Ticks);
        Assert.Equal(0, loop.NextTickIndex);
    }

    [Fact]
    public void Update_ResumesPendingTimeAfterPreviouslyFailedTick()
    {
        var clock = new SimulationClock();
        var loop = new SimulationLoop(SessionId.New(), clock, timeSource: new FakeMonotonicTimeSource());
        var failed = loop.Update(TimeSpan.FromSeconds(1),
            _ => Result.Failure(new Error(
                "test.failure", "Failure.", ErrorSeverity.Error)));

        var resumed = loop.Update(TimeSpan.Zero, _ => Result.Success());

        Assert.True(failed.IsFailure);
        Assert.True(resumed.IsSuccess);
        Assert.Equal(1, resumed.Value.TicksExecuted);
        Assert.Equal(1, loop.NextTickIndex);
        Assert.Equal(TimeSpan.TicksPerSecond, clock.CurrentInstant.Ticks);
    }

    [Fact]
    public void Update_DoesNotExecuteWhenThereIsNoCompleteTick()
    {
        var clock = new SimulationClock();
        var loop = new SimulationLoop(SessionId.New(), clock);
        var executed = 0;

        var result = loop.Update(TimeSpan.FromMilliseconds(500), _ =>
        {
            executed++;
            return Result.Success();
        });

        Assert.True(result.IsSuccess);
        Assert.Equal(0, executed);
        Assert.Equal(0, result.Value.TicksExecuted);
        Assert.False(result.Value.IsBehind);
        Assert.Equal(TimeSpan.FromMilliseconds(500).Ticks,
            result.Value.PendingDuration.Ticks);
    }

    [Fact]
    public void Update_LongRunKeepsExactClockAndTickIndex()
    {
        const int ticks = 10_000;
        const long stepTicks = 10;
        var clock = new SimulationClock(new SimulationDuration(stepTicks));
        var loop = new SimulationLoop(
            SessionId.New(), clock,
            new SimulationLoopOptions(
                maxTicksPerUpdate: ticks,
                maxUpdateDuration: TimeSpan.MaxValue),
            new FakeMonotonicTimeSource());

        var result = loop.Update(TimeSpan.FromTicks(ticks * stepTicks), _ => Result.Success());

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(ticks, result.Value.TicksExecuted);
        Assert.Equal(ticks, loop.NextTickIndex);
        Assert.Equal(ticks * stepTicks, clock.CurrentInstant.Ticks);
        Assert.Equal(SimulationDuration.Zero, clock.PendingDuration);
        Assert.Equal(0m, clock.PendingFractionalTicks);
    }

    [Fact]
    public void Update_MaxTickIndexReturnsFailureWithoutExecutingTick()
    {
        var clock = new SimulationClock();
        var loop = new SimulationLoop(
            SessionId.New(), clock, initialTickIndex: long.MaxValue,
            timeSource: new FakeMonotonicTimeSource());
        var executed = 0;

        var result = loop.Update(TimeSpan.FromSeconds(1), _ =>
        {
            executed++;
            return Result.Success();
        });

        Assert.True(result.IsFailure);
        Assert.Equal("simulation_loop.tick_index_overflow", result.Error?.Code);
        Assert.Equal(0, executed);
        Assert.Equal(long.MaxValue, loop.NextTickIndex);
        Assert.Equal(TimeSpan.TicksPerSecond, clock.PendingDuration.Ticks);
    }

    [Fact]
    public void Update_TimeOverflowReturnsFailureWithoutMutatingClock()
    {
        var clock = new SimulationClock(initialSpeed: SimulationSpeed.Accelerated);
        var loop = new SimulationLoop(
            SessionId.New(), clock, timeSource: new FakeMonotonicTimeSource());

        var result = loop.Update(TimeSpan.MaxValue, _ => Result.Success());

        Assert.True(result.IsFailure);
        Assert.Equal("simulation_loop.time_overflow", result.Error?.Code);
        Assert.Equal(SimulationInstant.Zero, clock.CurrentInstant);
        Assert.Equal(SimulationDuration.Zero, clock.PendingDuration);
        Assert.Equal(0, loop.NextTickIndex);
    }

    [Fact]
    public void Update_TickExceptionDoesNotCommitTimeOrTickIndex()
    {
        var clock = new SimulationClock();
        var loop = new SimulationLoop(
            SessionId.New(), clock, timeSource: new FakeMonotonicTimeSource());

        var result = loop.Update(TimeSpan.FromSeconds(1),
            _ => throw new InvalidOperationException("Unexpected tick exception."));

        Assert.True(result.IsFailure);
        Assert.Equal("simulation_loop.tick_exception", result.Error?.Code);
        Assert.Equal(SimulationInstant.Zero, clock.CurrentInstant);
        Assert.Equal(TimeSpan.TicksPerSecond, clock.PendingDuration.Ticks);
        Assert.Equal(0, loop.NextTickIndex);
    }

    [Fact]
    public void Constructor_RejectsEmptySessionId()
    {
        Assert.Throws<ArgumentException>(() =>
            new SimulationLoop(default, new SimulationClock()));
    }

    [Fact]
    public void Constructor_RejectsNegativeInitialTickIndex()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new SimulationLoop(SessionId.New(), new SimulationClock(),
                initialTickIndex: -1));
    }

    private sealed class FakeMonotonicTimeSource : IMonotonicTimeSource
    {
        private long _ticks;

        public long GetTimestamp() => _ticks;

        public TimeSpan GetElapsedTime(long startingTimestamp, long endingTimestamp)
            => TimeSpan.FromTicks(endingTimestamp - startingTimestamp);

        public void Advance(TimeSpan duration)
            => _ticks = checked(_ticks + duration.Ticks);
    }
}
