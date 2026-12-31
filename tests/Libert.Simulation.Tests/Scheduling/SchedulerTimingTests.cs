using Libert.Core.Identity;
using Libert.Core.Time;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Systems;

namespace Libert.Simulation.Tests.Scheduling;

public sealed class SchedulerTimingTests
{
    private const long Second = TimeSpan.TicksPerSecond;
    private static readonly SessionId Session = SessionId.New();

    [Fact]
    public async Task SystemOfEveryTick_ReceivesTheFixedStep()
    {
        var system = new FakeSystem("test.every-tick");
        var scheduler = await StartAsync(system);

        RunTicks(scheduler, 0, 100);

        Assert.Equal(100, system.Contexts.Count);
        Assert.All(system.Contexts, context => Assert.Equal(Second, context.Delta.Ticks));
    }

    [Fact]
    public async Task PeriodicSystem_ReceivesAllTheTimeSinceItsLastRun()
    {
        var system = new FakeSystem("test.hunger", interval: Seconds(60));
        var scheduler = await StartAsync(system);

        RunTicks(scheduler, 0, 3601);

        Assert.Equal(61, system.Contexts.Count);
        Assert.Equal(Second, system.Contexts[0].Delta.Ticks);
        Assert.All(system.Contexts.Skip(1), context => Assert.Equal(60 * Second, context.Delta.Ticks));
        Assert.Equal(3601 * Second, system.Contexts.Sum(context => context.Delta.Ticks));
    }

    [Fact]
    public async Task PeriodicSystem_KeepsItsPaceWhenTheTickDoesNotDivideTheInterval()
    {
        var system = new FakeSystem("test.pace", interval: Seconds(2.5));
        var scheduler = await StartAsync(system);

        RunTicks(scheduler, 0, 3600);

        Assert.Equal(1440, system.Contexts.Count);
        Assert.Equal([0, 3, 5, 8, 10], system.Contexts.Take(5).Select(context => context.TickIndex));
    }

    [Fact]
    public async Task LateRun_NeitherShiftsNorRepeatsTheFollowingOnes()
    {
        var system = new FakeSystem("test.late", interval: Seconds(10))
        {
            OnExecute = context => context.TickIndex is > 0 and < 35
                ? SystemExecutionResult.Skipped()
                : SystemExecutionResult.Completed()
        };
        var scheduler = await StartAsync(system);

        RunTicks(scheduler, 0, 61);

        var completed = system.Contexts.Where(context => context.TickIndex is 0 or >= 35).ToArray();
        Assert.Equal([0, 35, 40, 50, 60], completed.Select(context => context.TickIndex));
        Assert.Equal([1, 35, 5, 10, 10], completed.Select(context => context.Delta.Ticks / Second));
    }

    [Fact]
    public async Task FirstRun_CountsTheTicksItSkipped()
    {
        var system = new FakeSystem("test.first")
        {
            OnExecute = context => context.TickIndex < 2
                ? SystemExecutionResult.Skipped()
                : SystemExecutionResult.Completed()
        };
        var scheduler = await StartAsync(system);

        RunTicks(scheduler, 0, 4);

        Assert.Equal([1, 2, 3, 1], system.Contexts.Select(context => context.Delta.Ticks / Second));
    }

    [Fact]
    public async Task IntervalBeyondTheTimeline_RunsOnlyOnce()
    {
        var system = new FakeSystem("test.once", interval: new SimulationDuration(long.MaxValue));
        var scheduler = await StartAsync(system);

        RunTicks(scheduler, 5, 100);

        Assert.Single(system.Contexts);
        Assert.Equal(SystemLifecycleState.Active, scheduler.States[system.Id]);
    }

    [Theory]
    [InlineData(100, 0, 40)]
    [InlineData(100, 10, 109)]
    public async Task TickBeforeTheEndOfThePreviousOne_IsRefused(long first, long length, long second)
    {
        var system = new FakeSystem("test.past");
        var scheduler = await StartAsync(system);
        scheduler.Execute(new SimulationStepContext(
            Session, 0, new SimulationInstant(first), new SimulationDuration(length)));

        Assert.Throws<ArgumentOutOfRangeException>(() => scheduler.Execute(new SimulationStepContext(
            Session, 1, new SimulationInstant(second), new SimulationDuration(1))));

        Assert.Single(system.Contexts);
        Assert.Equal(SystemLifecycleState.Active, scheduler.States[system.Id]);
        scheduler.Execute(new SimulationStepContext(
            Session, 1, new SimulationInstant(first + length), new SimulationDuration(1)));
        Assert.Equal(2, system.Contexts.Count);
    }

    [Fact]
    public async Task DefaultContext_IsRefusedWithoutChangingTheSchedule()
    {
        var system = new FakeSystem("test.default-context");
        var scheduler = await StartAsync(system);

        Assert.Throws<ArgumentException>(() => scheduler.Execute(default));

        var capture = scheduler.CaptureSystemStates();
        Assert.True(capture.IsSuccess);
        Assert.Null(Assert.Single(capture.Value).HandledUntil);
        Assert.Empty(system.Contexts);
    }

    private static SimulationDuration Seconds(double seconds)
        => new((long)(seconds * Second));

    private static void RunTicks(SimulationScheduler scheduler, int first, int count)
    {
        for (var index = first; index < first + count; index++)
            scheduler.Execute(new SimulationStepContext(
                Session, index, new SimulationInstant(index * Second), new SimulationDuration(Second)));
    }

    private static async Task<SimulationScheduler> StartAsync(FakeSystem system)
    {
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(system).IsSuccess);
        Assert.True((await scheduler.InitializeAsync()).IsSuccess);
        return scheduler;
    }
}
