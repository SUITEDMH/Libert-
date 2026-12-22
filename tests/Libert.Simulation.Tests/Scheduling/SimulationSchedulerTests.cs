using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Systems;

namespace Libert.Simulation.Tests.Scheduling;

public sealed class SimulationSchedulerTests
{
    [Fact]
    public async Task InitializeAndExecute_UsesPhasePriorityAndDependencyOrder()
    {
        var scheduler = new SimulationScheduler();
        var calls = new List<string>();
        var low = CreateSystem("test.low", SimulationPhase.ScheduledSystems, SystemPriority.Low, calls);
        var high = CreateSystem("test.high", SimulationPhase.ScheduledSystems, SystemPriority.High, calls);
        var dependent = CreateSystem("test.dependent", SimulationPhase.ScheduledSystems, SystemPriority.Critical, calls,
            [ContentId.Parse("test.low")]);
        var critical = CreateSystem("test.critical", SimulationPhase.CriticalSystems, SystemPriority.Low, calls);

        Assert.True(scheduler.Register(low).IsSuccess);
        Assert.True(scheduler.Register(high).IsSuccess);
        Assert.True(scheduler.Register(dependent).IsSuccess);
        Assert.True(scheduler.Register(critical).IsSuccess);

        Assert.True((await scheduler.InitializeAsync()).IsSuccess);
        calls.Clear();
        var records = scheduler.Execute(Context(0));

        Assert.Equal(new[] { "test.critical", "test.high", "test.low", "test.dependent" }, calls);
        Assert.Equal(4, records.Count);
    }

    [Fact]
    public async Task Execute_RespectsTheInterval()
    {
        var scheduler = new SimulationScheduler();
        var calls = new List<string>();
        var system = CreateSystem("test.periodic", SimulationPhase.ScheduledSystems, SystemPriority.Normal, calls,
            interval: new SimulationDuration(10));

        scheduler.Register(system);
        Assert.True((await scheduler.InitializeAsync()).IsSuccess);
        calls.Clear();

        scheduler.Execute(Context(0));
        scheduler.Execute(Context(9));
        scheduler.Execute(Context(10));

        Assert.Equal(2, calls.Count);
    }

    [Fact]
    public async Task FailedSystem_IsFaultedAndOtherSystemsContinue()
    {
        var scheduler = new SimulationScheduler();
        var calls = new List<string>();
        var failed = CreateSystem("test.failed", SimulationPhase.ScheduledSystems, SystemPriority.High, calls,
            execute: _ => SystemExecutionResult.Failed(
                new Error("test.failure", "Expected test failure.", ErrorSeverity.Error)));
        var following = CreateSystem("test.following", SimulationPhase.ScheduledSystems, SystemPriority.Normal, calls);

        scheduler.Register(failed);
        scheduler.Register(following);
        Assert.True((await scheduler.InitializeAsync()).IsSuccess);
        calls.Clear();

        var records = scheduler.Execute(Context(0));

        Assert.Equal(new[] { "test.failed", "test.following" }, calls);
        Assert.Equal(SystemLifecycleState.Faulted, scheduler.States[failed.Descriptor.Id]);
        Assert.Equal(2, records.Count);
    }

    [Fact]
    public async Task FailedSystem_DisablesTheSystemsThatNeedItAndSaysWhy()
    {
        var failure = FakeSystem.Error("test.failure");
        var failed = new FakeSystem("test.a-failed") { OnExecute = _ => SystemExecutionResult.Failed(failure) };
        var dependent = new FakeSystem("test.b-dependent", dependencies: "test.a-failed");
        var following = new FakeSystem("test.c-following");
        var scheduler = new SimulationScheduler();
        scheduler.Register(failed);
        scheduler.Register(dependent);
        scheduler.Register(following);
        Assert.True((await scheduler.InitializeAsync()).IsSuccess);

        var records = scheduler.Execute(Context(0));
        scheduler.Execute(Context(1));

        Assert.Equal(
            [SystemExecutionStatus.Failed, SystemExecutionStatus.Skipped, SystemExecutionStatus.Completed],
            records.Select(record => record.Result.Status));
        Assert.Equal((1, 0, 2), (failed.Contexts.Count, dependent.Contexts.Count, following.Contexts.Count));
        Assert.Equal(SystemLifecycleState.Disabled, scheduler.States[dependent.Id]);
        Assert.Equal(failure, scheduler.Failures[failed.Id]);
        Assert.Equal("scheduler.dependency_lost", scheduler.Failures[dependent.Id].Code);
        Assert.Contains("[test.failure]", scheduler.Failures[dependent.Id].Message);
    }

    [Fact]
    public async Task CriticalSystem_ThatLosesADependency_FailsAndEndsTheTick()
    {
        var failed = new FakeSystem("test.a-failed")
        {
            OnExecute = _ => SystemExecutionResult.Failed(FakeSystem.Error("test.failure"))
        };
        var critical = new FakeSystem("test.b-critical", isCritical: true, dependencies: "test.a-failed");
        var following = new FakeSystem("test.c-following");
        var scheduler = new SimulationScheduler();
        scheduler.Register(failed);
        scheduler.Register(critical);
        scheduler.Register(following);
        Assert.True((await scheduler.InitializeAsync()).IsSuccess);

        var records = scheduler.Execute(Context(0));

        Assert.Equal([failed.Id, critical.Id], records.Select(record => record.SystemId));
        Assert.Equal(SystemExecutionStatus.Failed, records[1].Result.Status);
        Assert.Equal("scheduler.critical_dependency_lost", records[1].Result.Error?.Code);
        Assert.Equal(ErrorSeverity.Critical, records[1].Result.Error?.Severity);
        Assert.Equal((0, 0), (critical.Contexts.Count, following.Contexts.Count));
    }

    [Fact]
    public async Task ThrowingSystem_IsFaultedAndTheExceptionIsKept()
    {
        var scheduler = new SimulationScheduler();
        var calls = new List<string>();
        var throwing = CreateSystem("test.a-throwing", SimulationPhase.ScheduledSystems, SystemPriority.Normal, calls,
            execute: _ => throw new InvalidOperationException("Boom."));
        var following = CreateSystem("test.b-following", SimulationPhase.ScheduledSystems, SystemPriority.Normal, calls);
        scheduler.Register(throwing);
        scheduler.Register(following);
        Assert.True((await scheduler.InitializeAsync()).IsSuccess);
        calls.Clear();

        var records = scheduler.Execute(Context(0));

        Assert.Equal(["test.a-throwing", "test.b-following"], calls);
        Assert.Equal(SystemLifecycleState.Faulted, scheduler.States[throwing.Descriptor.Id]);
        var error = records[0].Result.Error;
        Assert.Equal("scheduler.execution_exception", error?.Code);
        Assert.Contains("Boom.", error?.Message);
        Assert.Contains(nameof(InvalidOperationException), error?.Details);
    }

    [Fact]
    public async Task DefaultExecutionResult_IsAFailure()
    {
        var scheduler = new SimulationScheduler();
        var system = CreateSystem("test.default", SimulationPhase.ScheduledSystems, SystemPriority.Normal, [],
            execute: _ => default);
        scheduler.Register(system);
        Assert.True((await scheduler.InitializeAsync()).IsSuccess);

        var record = Assert.Single(scheduler.Execute(Context(0)));

        Assert.Equal(SystemExecutionStatus.Failed, record.Result.Status);
        Assert.Equal("scheduler.invalid_result", record.Result.Error?.Code);
        Assert.Equal(SystemLifecycleState.Faulted, scheduler.States[system.Descriptor.Id]);
    }

    [Fact]
    public async Task Initialize_RejectsMissingDependency()
    {
        var scheduler = new SimulationScheduler();
        scheduler.Register(CreateSystem("test.dependent", SimulationPhase.ScheduledSystems, SystemPriority.Normal,
            [], [ContentId.Parse("test.missing")]));

        var result = await scheduler.InitializeAsync();

        Assert.True(result.IsFailure);
        Assert.Equal("scheduler.missing_dependency", result.Error?.Code);
    }

    [Fact]
    public async Task Initialize_RejectsADependencyThatRunsAfterTheSystemThatNeedsIt()
    {
        var scheduler = new SimulationScheduler();
        var calls = new List<string>();
        scheduler.Register(CreateSystem("test.late", SimulationPhase.InteractionResolution, SystemPriority.Normal, calls));
        scheduler.Register(CreateSystem("test.dependent", SimulationPhase.ScheduledSystems, SystemPriority.Normal, calls,
            [ContentId.Parse("test.late")]));

        var result = await scheduler.InitializeAsync();

        Assert.Equal("scheduler.dependency_phase_order", result.Error?.Code);
        Assert.Empty(calls);
    }

    [Fact]
    public async Task Stop_UsesReverseExecutionOrder()
    {
        var scheduler = new SimulationScheduler();
        var calls = new List<string>();
        var first = CreateSystem("test.first", SimulationPhase.CriticalSystems, SystemPriority.Normal, calls);
        var second = CreateSystem("test.second", SimulationPhase.ScheduledSystems, SystemPriority.Normal, calls,
            [ContentId.Parse("test.first")]);

        scheduler.Register(first);
        scheduler.Register(second);
        Assert.True((await scheduler.InitializeAsync()).IsSuccess);
        calls.Clear();

        Assert.True((await scheduler.StopAsync()).IsSuccess);

        Assert.Equal(new[] { "stop:test.second", "stop:test.first" }, calls);
    }

    [Fact]
    public void Register_RejectsDuplicateIds()
    {
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(CreateSystem("test.one", SimulationPhase.ScheduledSystems, SystemPriority.Normal, [])).IsSuccess);
        var duplicate = scheduler.Register(CreateSystem("test.one", SimulationPhase.ScheduledSystems, SystemPriority.Normal, []));

        Assert.True(duplicate.IsFailure);
        Assert.Equal("scheduler.duplicate_system", duplicate.Error?.Code);
    }

    private static SimulationStepContext Context(long instant)
        => new(SessionId.New(), instant, new SimulationInstant(instant), SimulationDuration.Zero);

    private static TestSystem CreateSystem(
        string id,
        SimulationPhase phase,
        SystemPriority priority,
        List<string> calls,
        IEnumerable<ContentId>? dependencies = null,
        SimulationDuration? interval = null,
        Func<SimulationStepContext, SystemExecutionResult>? execute = null)
        => new(
            new SystemDescriptor(ContentId.Parse(id), 1, phase, priority,
                interval ?? SimulationDuration.Zero, dependencies),
            calls, execute);

    private sealed class TestSystem(
        SystemDescriptor descriptor,
        List<string> calls,
        Func<SimulationStepContext, SystemExecutionResult>? execute) : ISimulationSystem
    {
        public SystemDescriptor Descriptor { get; } = descriptor;

        public ValueTask<Result> InitializeAsync(CancellationToken cancellationToken)
        {
            calls.Add($"init:{Descriptor.Id}");
            return ValueTask.FromResult(Result.Success());
        }

        public SystemExecutionResult Execute(in SimulationStepContext context)
        {
            calls.Add(Descriptor.Id.Value);
            return execute?.Invoke(context) ?? SystemExecutionResult.Completed();
        }

        public ValueTask<Result> StopAsync(CancellationToken cancellationToken)
        {
            calls.Add($"stop:{Descriptor.Id}");
            return ValueTask.FromResult(Result.Success());
        }
    }
}
