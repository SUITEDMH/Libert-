using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Systems;

namespace Libert.Robustness.Tests;

/// <summary>
/// Second robustness wave, scheduler angle: what happens when a system does
/// not complete - it skips, or returns a default (invalid) result. The
/// scheduler must neither advance its handled time nor plan a next run for
/// a skipped system, and an invalid result must fault only that system.
/// </summary>
public sealed class SchedulerSkippedAndInvalidTests
{
    private static readonly SimulationDuration Step =
        new(TimeSpan.TicksPerSecond);

    private static async Task<SimulationScheduler> StartedAsync(
        ISimulationSystem system)
    {
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(system).IsSuccess);
        Assert.True((await scheduler.InitializeAsync()).IsSuccess);
        return scheduler;
    }

    private static SimulationStepContext Context(long tick)
        => new(SessionId.New(), tick, new SimulationInstant(tick * Step.Ticks), Step);

    [Fact]
    public async Task SkippedRuns_DoNotAdvanceHandledTime_NorPlanANextRun()
    {
        // Interval 3 ticks, but the first three runs skip: the system is
        // due again on every tick and the delta keeps growing from the
        // first run, until a completion finally plans the next one.
        var calls = 0;
        var system = new ProbeSystem("test.skipper", interval: new SimulationDuration(3 * Step.Ticks),
            execute: _ => ++calls < 4
                ? SystemExecutionResult.Skipped()
                : SystemExecutionResult.Completed());
        var scheduler = await StartedAsync(system);

        for (var tick = 0; tick < 4; tick++)
            scheduler.Execute(Context(tick));

        Assert.Equal(
            [Step.Ticks, 2 * Step.Ticks, 3 * Step.Ticks, 4 * Step.Ticks],
            system.Contexts.Select(context => context.Delta.Ticks));
        Assert.Equal(SystemLifecycleState.Active, scheduler.States[system.Descriptor.Id]);
        Assert.Empty(scheduler.Failures);

        // The completed run planned the next one three ticks later: ticks
        // 4 and 5 must not run it, tick 6 must.
        scheduler.Execute(Context(4));
        scheduler.Execute(Context(5));
        Assert.Equal(4, system.Contexts.Count);
        scheduler.Execute(Context(6));
        Assert.Equal(5, system.Contexts.Count);
        Assert.Equal(6 * Step.Ticks, system.Contexts[^1].Instant.Ticks);
    }

    [Fact]
    public async Task SkippedForever_StaysActiveAndRunsEveryTick()
    {
        var system = new ProbeSystem("test.always-skips",
            interval: new SimulationDuration(5 * Step.Ticks),
            execute: _ => SystemExecutionResult.Skipped());
        var scheduler = await StartedAsync(system);

        for (var tick = 0; tick < 6; tick++)
            scheduler.Execute(Context(tick));

        Assert.Equal(6, system.Contexts.Count);
        Assert.Equal(SystemLifecycleState.Active, scheduler.States[system.Descriptor.Id]);
        Assert.Empty(scheduler.Failures);
    }

    [Fact]
    public async Task DefaultResult_IsAFailureThatFaultsOnlyThatSystem()
    {
        var broken = new ProbeSystem("test.invalid",
            execute: _ => default);
        var healthy = new ProbeSystem("test.healthy");
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(broken).IsSuccess);
        Assert.True(scheduler.Register(healthy).IsSuccess);
        Assert.True((await scheduler.InitializeAsync()).IsSuccess);

        var records = scheduler.Execute(Context(0));

        Assert.Equal(SystemExecutionStatus.Failed,
            records.Single(record => record.SystemId == broken.Descriptor.Id).Result.Status);
        Assert.Equal("scheduler.invalid_result",
            records.Single(record => record.SystemId == broken.Descriptor.Id).Result.Error?.Code);
        Assert.Equal(SystemLifecycleState.Faulted, scheduler.States[broken.Descriptor.Id]);
        Assert.Equal(SystemLifecycleState.Active, scheduler.States[healthy.Descriptor.Id]);

        // A faulted system is not attempted again, the healthy one still runs.
        scheduler.Execute(Context(1));
        Assert.Equal(1, broken.Contexts.Count);
        Assert.Equal(2, healthy.Contexts.Count);
    }

    private sealed class ProbeSystem(
        string id,
        SimulationDuration interval = default,
        Func<SimulationStepContext, SystemExecutionResult>? execute = null) : ISimulationSystem
    {
        public SystemDescriptor Descriptor { get; } = new(
            ContentId.Parse(id), 1, SimulationPhase.ScheduledSystems,
            SystemPriority.Normal, interval);

        public List<SimulationStepContext> Contexts { get; } = [];

        public ValueTask<Result> InitializeAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult(Result.Success());

        public SystemExecutionResult Execute(in SimulationStepContext context)
        {
            Contexts.Add(context);
            return execute?.Invoke(context) ?? SystemExecutionResult.Completed();
        }

        public ValueTask<Result> StopAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult(Result.Success());
    }
}
