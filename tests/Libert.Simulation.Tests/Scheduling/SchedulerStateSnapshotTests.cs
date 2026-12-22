using System.Collections.Generic;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Systems;

namespace Libert.Simulation.Tests.Scheduling;

public sealed class SchedulerStateSnapshotTests
{
    [Fact]
    public async Task States_ExposeImmutableSnapshotsThatDoNotChangeAfterTransitions()
    {
        var scheduler = new SimulationScheduler();
        var system = new TestSystem();
        Assert.True(scheduler.Register(system).IsSuccess);

        var registered = scheduler.States;
        var mutableView = Assert.IsAssignableFrom<IDictionary<ContentId, SystemLifecycleState>>(registered);
        Assert.Throws<NotSupportedException>(() =>
            mutableView[system.Descriptor.Id] = SystemLifecycleState.Faulted);

        Assert.True((await scheduler.InitializeAsync()).IsSuccess);
        var active = scheduler.States;

        Assert.Equal(SystemLifecycleState.Registered, registered[system.Descriptor.Id]);
        Assert.Equal(SystemLifecycleState.Active, active[system.Descriptor.Id]);

        Assert.True((await scheduler.StopAsync()).IsSuccess);

        Assert.Equal(SystemLifecycleState.Active, active[system.Descriptor.Id]);
        Assert.Equal(SystemLifecycleState.Stopped, scheduler.States[system.Descriptor.Id]);
    }

    private sealed class TestSystem : ISimulationSystem
    {
        public SystemDescriptor Descriptor { get; } = new(
            ContentId.Parse("test.state-snapshot"),
            contractVersion: 1,
            SimulationPhase.ScheduledSystems,
            SystemPriority.Normal,
            SimulationDuration.Zero);

        public ValueTask<Result> InitializeAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult(Result.Success());

        public SystemExecutionResult Execute(in SimulationStepContext context)
            => SystemExecutionResult.Skipped();

        public ValueTask<Result> StopAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult(Result.Success());
    }
}
