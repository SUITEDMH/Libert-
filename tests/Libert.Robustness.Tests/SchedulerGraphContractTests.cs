using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Systems;

namespace Libert.Robustness.Tests;

/// <summary>
/// Third robustness wave, interconnection angle: the scheduler is the seam
/// where systems from different modules meet, so its dependency graph is a
/// contract and not a convenience. These tests pin that contract: what is
/// refused before anything runs, and what the execution order must be
/// whatever the order of registration, since replay and restore depend on it.
/// </summary>
public sealed class SchedulerGraphContractTests
{
    private static readonly SimulationDuration Step =
        new(TimeSpan.TicksPerSecond);

    private static SimulationStepContext Context(long tick)
        => new(SessionId.New(), tick,
            new SimulationInstant(tick * Step.Ticks), Step);

    private static async Task<Result> InitializeAsync(
        SimulationScheduler scheduler, params ISimulationSystem[] systems)
    {
        foreach (var system in systems)
            Assert.True(scheduler.Register(system).IsSuccess,
                $"registration refusée : {system.Descriptor.Id}");

        return await scheduler.InitializeAsync();
    }

    [Fact]
    public async Task MissingDependency_IsRefusedBeforeAnythingRuns()
    {
        // A system may be registered referencing a module that is not
        // composed: the refusal must come at initialization, with its own
        // code, and must leave the system untouched instead of half started.
        var dependent = new GraphProbe("test.dependent",
            dependencies: ["test.absent"]);
        var scheduler = new SimulationScheduler();

        var result = await InitializeAsync(scheduler, dependent);

        Assert.True(result.IsFailure);
        Assert.Equal("scheduler.missing_dependency", result.Error!.Code);
        Assert.Equal(SystemLifecycleState.Registered,
            scheduler.States[dependent.Descriptor.Id]);
        Assert.Empty(dependent.Contexts);

        // Nothing to tick: the scheduler refuses to execute a step that was
        // never initialized, instead of running a partial graph.
        Assert.Throws<InvalidOperationException>(
            () => { scheduler.Execute(Context(0)); });
        Assert.Empty(dependent.Contexts);
    }

    [Fact]
    public async Task TwoSystemsDependingOnEachOther_AreRefused()
    {
        // A cycle cannot be ordered, and must not be broken silently: any
        // order would make the result of a tick depend on registration.
        var first = new GraphProbe("test.first", dependencies: ["test.second"]);
        var second = new GraphProbe("test.second", dependencies: ["test.first"]);
        var scheduler = new SimulationScheduler();

        var result = await InitializeAsync(scheduler, first, second);

        Assert.True(result.IsFailure);
        Assert.Equal("scheduler.dependency_cycle", result.Error!.Code);
        Assert.Empty(first.Contexts);
        Assert.Empty(second.Contexts);
    }

    [Fact]
    public async Task ADependencyScheduledAfterItsDependent_IsRefused()
    {
        // Phases are a coarse contract: a dependency that only becomes ready
        // in a later phase cannot feed the system that needs it in the same
        // tick, so the composition is wrong and must be refused.
        var dependent = new GraphProbe("test.early",
            dependencies: ["test.late"],
            phase: SimulationPhase.CommandCollection);
        var late = new GraphProbe("test.late",
            phase: SimulationPhase.ScheduledSystems);
        var scheduler = new SimulationScheduler();

        var result = await InitializeAsync(scheduler, dependent, late);

        Assert.True(result.IsFailure);
        Assert.Equal("scheduler.dependency_phase_order", result.Error!.Code);
    }

    [Fact]
    public async Task ASystemRegisteredTwice_IsRefusedAndTheFirstOneStays()
    {
        // A duplicate id is two systems sharing one identity: it would make
        // the capture ambiguous, so the second is refused and the first one
        // must be the one that runs.
        var first = new GraphProbe("test.twin",
            execute: _ => SystemExecutionResult.Completed());
        var second = new GraphProbe("test.twin",
            execute: _ => SystemExecutionResult.Completed());
        var scheduler = new SimulationScheduler();

        Assert.True(scheduler.Register(first).IsSuccess);
        var duplicate = scheduler.Register(second);

        Assert.True(duplicate.IsFailure);
        Assert.Equal("scheduler.duplicate_system", duplicate.Error!.Code);

        Assert.True((await scheduler.InitializeAsync()).IsSuccess);
        scheduler.Execute(Context(0));

        Assert.Single(first.Contexts);
        Assert.Empty(second.Contexts);
    }

    [Fact]
    public async Task RegisteringAfterInitialization_IsRefused()
    {
        // The execution order is frozen once the first system starts, so a
        // late system would never run and would never be captured.
        var early = new GraphProbe("test.early");
        var late = new GraphProbe("test.late");
        var scheduler = new SimulationScheduler();

        var result = await InitializeAsync(scheduler, early);
        Assert.True(result.IsSuccess);

        var refused = scheduler.Register(late);

        Assert.True(refused.IsFailure);
        Assert.Equal("scheduler.registration_closed", refused.Error!.Code);
        Assert.False(scheduler.States.ContainsKey(late.Descriptor.Id));
    }

    [Fact]
    public async Task ExecutionOrder_FollowsDependencies_NotRegistrationOrder()
    {
        // The dependent is registered first, and has the better priority: the
        // graph must still run its dependency before it, otherwise the
        // dependent reads a state that is one tick old.
        var order = new List<string>();
        var dependent = new GraphProbe("test.dependent",
            dependencies: ["test.dependency"],
            priority: SystemPriority.Critical,
            execute: _ =>
            {
                order.Add("dependent");
                return SystemExecutionResult.Completed();
            });
        var dependency = new GraphProbe("test.dependency",
            priority: SystemPriority.Low,
            execute: _ =>
            {
                order.Add("dependency");
                return SystemExecutionResult.Completed();
            });
        var scheduler = new SimulationScheduler();

        var result = await InitializeAsync(scheduler, dependent, dependency);
        Assert.True(result.IsSuccess, $"{result.Error?.Code}");

        scheduler.Execute(Context(0));

        Assert.Equal(["dependency", "dependent"], order);
    }

    [Fact]
    public async Task IndependentSystems_RunByPriorityThenId_WhateverTheOrder()
    {
        // Determinism of the tick: between two systems that do not depend on
        // each other, priority decides, then the id, never registration
        // order. A save replayed elsewhere must see the same sequence.
        var order = new List<string>();
        GraphProbe Probe(string id, SystemPriority priority)
            => new(id, priority: priority,
                execute: _ =>
                {
                    order.Add(id);
                    return SystemExecutionResult.Completed();
                });

        var low = Probe("test.a", SystemPriority.Low);
        var highZulu = Probe("test.zulu", SystemPriority.High);
        var highBravo = Probe("test.bravo", SystemPriority.High);
        var scheduler = new SimulationScheduler();

        var result = await InitializeAsync(scheduler, low, highZulu, highBravo);
        Assert.True(result.IsSuccess, $"{result.Error?.Code}");

        scheduler.Execute(Context(0));

        Assert.Equal(["test.bravo", "test.zulu", "test.a"], order);
    }

    [Fact]
    public async Task ASecondarySystemLosingItsDependency_IsDisabled_AndTheRestKeepsRunning()
    {
        // One faulty system must not take down the systems that have nothing
        // to do with it, but the ones that read its state must stop running
        // rather than read a state nobody updates any more.
        var faulty = new GraphProbe("test.faulty",
            execute: _ => SystemExecutionResult.Failed(
                new Error("test.broken", "panne volontaire", ErrorSeverity.Error)));
        var dependent = new GraphProbe("test.dependent",
            dependencies: ["test.faulty"]);
        var lonely = new GraphProbe("test.lonely");
        var scheduler = new SimulationScheduler();

        var result = await InitializeAsync(scheduler, faulty, dependent, lonely);
        Assert.True(result.IsSuccess, $"{result.Error?.Code}");

        var firstTick = scheduler.Execute(Context(0));
        scheduler.Execute(Context(1));

        Assert.Equal(SystemLifecycleState.Faulted, scheduler.States[faulty.Descriptor.Id]);
        Assert.Equal(SystemLifecycleState.Disabled, scheduler.States[dependent.Descriptor.Id]);
        Assert.Equal(SystemLifecycleState.Active, scheduler.States[lonely.Descriptor.Id]);

        Assert.Equal("scheduler.dependency_lost", scheduler.Failures[dependent.Descriptor.Id].Code);
        Assert.Equal("test.broken", scheduler.Failures[faulty.Descriptor.Id].Code);

        // The disabled system is announced once, as skipped, then disappears
        // from the records instead of pretending to run every tick.
        var dependentRecord = Assert.Single(
            firstTick, record => record.SystemId == dependent.Descriptor.Id);
        Assert.Equal(SystemExecutionStatus.Skipped, dependentRecord.Result.Status);

        Assert.Empty(dependent.Contexts);
        Assert.Single(faulty.Contexts);
        Assert.Equal(2, lonely.Contexts.Count);
        Assert.DoesNotContain(
            scheduler.Execute(Context(2)), record => record.SystemId == dependent.Descriptor.Id);
    }

    [Fact]
    public async Task ADependencyThatFailsToStart_DisablesItsDependent_WithoutFailingTheWhole()
    {
        // The losing side of the isolation rule, at the other moment it can
        // happen: a module that refuses to start takes down only the modules
        // that declared they need it, and the rest of the session starts.
        var faulty = new GraphProbe("test.faulty",
            initialize: () => Result.Failure(
                new Error("test.refused", "démarrage refusé", ErrorSeverity.Error)));
        var dependent = new GraphProbe("test.dependent",
            dependencies: ["test.faulty"]);
        var lonely = new GraphProbe("test.lonely");
        var scheduler = new SimulationScheduler();

        var result = await InitializeAsync(scheduler, faulty, dependent, lonely);

        Assert.True(result.IsSuccess,
            $"une panne secondaire ne doit pas refuser tout le monde : {result.Error?.Code}");
        Assert.Equal(SystemLifecycleState.Faulted, scheduler.States[faulty.Descriptor.Id]);
        Assert.Equal(SystemLifecycleState.Disabled, scheduler.States[dependent.Descriptor.Id]);
        Assert.Equal(SystemLifecycleState.Active, scheduler.States[lonely.Descriptor.Id]);
        Assert.Equal("test.refused", scheduler.Failures[faulty.Descriptor.Id].Code);
        Assert.Equal("scheduler.dependency_lost", scheduler.Failures[dependent.Descriptor.Id].Code);

        var records = scheduler.Execute(Context(0));

        Assert.Single(records);
        Assert.Equal(SystemExecutionStatus.Completed, records[0].Result.Status);
        Assert.Empty(dependent.Contexts);
    }

    [Fact]
    public async Task ACriticalSystemLosingItsDependency_StopsTheTick()
    {
        // A critical dependent cannot be isolated: its tick is aborted, which
        // also costs the independent systems the ticks that follow it. The
        // session is told, through the severity, that this is not a warning.
        var faulty = new GraphProbe("test.faulty",
            execute: _ => SystemExecutionResult.Failed(
                new Error("test.broken", "panne volontaire", ErrorSeverity.Error)));
        var dependent = new GraphProbe("test.dependent",
            dependencies: ["test.faulty"], isCritical: true);
        var lonely = new GraphProbe("test.lonely");
        var scheduler = new SimulationScheduler();

        var result = await InitializeAsync(scheduler, faulty, dependent, lonely);
        Assert.True(result.IsSuccess, $"{result.Error?.Code}");

        var firstTick = scheduler.Execute(Context(0));

        Assert.Equal(2, firstTick.Count);
        Assert.DoesNotContain(firstTick, record => record.SystemId == lonely.Descriptor.Id);
        Assert.Empty(lonely.Contexts);

        var lost = scheduler.Failures[dependent.Descriptor.Id];
        Assert.Equal("scheduler.critical_dependency_lost", lost.Code);
        Assert.Equal(ErrorSeverity.Critical, lost.Severity);
        Assert.Equal(SystemLifecycleState.Disabled, scheduler.States[dependent.Descriptor.Id]);

        // The next tick is free again: the faulted pair is out of the way.
        scheduler.Execute(Context(1));
        Assert.Single(lonely.Contexts);
    }

    /// <summary>
    /// Probe system with a configurable graph position. It records the ticks
    /// it receives so the tests can tell a system that ran from one that was
    /// only declared.
    /// </summary>
    private sealed class GraphProbe : ISimulationSystem
    {
        private readonly Func<SimulationStepContext, SystemExecutionResult>? _execute;
        private readonly Func<Result>? _initialize;

        public GraphProbe(
            string id,
            string[]? dependencies = null,
            SimulationPhase phase = SimulationPhase.ScheduledSystems,
            SystemPriority priority = SystemPriority.Normal,
            SimulationDuration interval = default,
            bool isCritical = false,
            Func<SimulationStepContext, SystemExecutionResult>? execute = null,
            Func<Result>? initialize = null)
        {
            Descriptor = new SystemDescriptor(
                ContentId.Parse(id),
                1,
                phase,
                priority,
                interval,
                dependencies?.Select(name => ContentId.Parse(name)).ToArray(),
                isCritical);
            _execute = execute;
            _initialize = initialize;
        }

        public SystemDescriptor Descriptor { get; }

        public List<SimulationStepContext> Contexts { get; } = [];

        public ValueTask<Result> InitializeAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult(_initialize?.Invoke() ?? Result.Success());

        public SystemExecutionResult Execute(in SimulationStepContext context)
        {
            Contexts.Add(context);
            return _execute?.Invoke(context) ?? SystemExecutionResult.Completed();
        }

        public ValueTask<Result> StopAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult(Result.Success());
    }
}
