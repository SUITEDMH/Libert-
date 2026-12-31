using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Simulation.Systems;
using Libert.World;

namespace Libert.AI.Tests;

public sealed class NpcObjectiveSystemTests
{
    [Fact]
    public void NeedsOwner_AppliesEffectsInOrderAndEnergyWinsAtInclusiveThresholds()
    {
        var (store, id, system, owner) = Build(
            new Needs(70, 30), NpcSimulationLevel.Detailed);

        var result = Execute(system, TimeSpan.FromSeconds(1));

        Assert.Equal(SystemExecutionStatus.Completed, result.Status);
        Assert.Equal(new Needs(70, 80), store.Get<Needs>(id).Value);
        var runtime = store.Get<NpcObjectiveRuntimeState>(id).Value;
        Assert.Equal(NpcObjectiveKind.Eat, runtime.Objective!.Value.Kind);
        Assert.Null(runtime.Objective.Value.HabitId);
        Assert.Single(owner.Batches);
        Assert.Equal(new NpcNeedsEffect(0, 50), owner.Batches[0].Single());
    }

    [Fact]
    public void AllLevels_MatchThePureTickReferenceAfterTheSameDuration()
    {
        var detailed = RunFor(240, NpcSimulationLevel.Detailed);
        var intermediate = RunFor(240, NpcSimulationLevel.Intermediate);
        var aggregated = RunFor(240, NpcSimulationLevel.Aggregated);

        var expected = NpcObjectiveState.Initial(new Needs(70, 100));
        for (var tick = 0; tick < 240; tick++)
        {
            var next = NpcSimulationLevels.Detailed(expected, NpcHabitCatalog.Default);
            Assert.True(next.IsSuccess);
            expected = next.Value.State;
        }

        Assert.Equal(expected.Needs, detailed.Needs);
        Assert.Equal(expected.Objective, detailed.Objective);
        Assert.Equal(detailed.Needs, intermediate.Needs);
        Assert.Equal(detailed.Objective, intermediate.Objective);
        Assert.Equal(detailed.Needs, aggregated.Needs);
        Assert.Equal(detailed.Objective, aggregated.Objective);
    }

    [Fact]
    public void FrozenProjection_DoesNotMutateOrAccumulateTheFrozenDelta()
    {
        var store = new EntityStore();
        var focus = store.Create().Value;
        Assert.True(store.Set(focus, new Location(new WorldPosition(0, 0))).IsSuccess);
        var id = store.Create().Value;
        Assert.True(store.Set(id, Needs.Fresh).IsSuccess);
        Assert.True(store.Set(id, new Location(new WorldPosition(10, 10))).IsSuccess);
        var initial = NpcObjectiveRuntimeState.Create(NpcSimulationLevel.Detailed);
        Assert.True(store.Set(id, initial).IsSuccess);
        var owner = new RecordingNeedsOwner(store);
        var system = new NpcObjectiveSystem(
            store, owner, focus: focus, radiusCells: 1);

        var frozen = Execute(system, TimeSpan.FromSeconds(1));

        Assert.Equal(SystemExecutionStatus.Completed, frozen.Status);
        Assert.Equal(initial, store.Get<NpcObjectiveRuntimeState>(id).Value);
        Assert.Equal(Needs.Fresh, store.Get<Needs>(id).Value);
        Assert.Empty(owner.Batches);

        Assert.True(store.Set(id, new Location(new WorldPosition(0, 0))).IsSuccess);
        var projected = Execute(system, TimeSpan.FromTicks(166_667));

        Assert.Equal(SystemExecutionStatus.Completed, projected.Status);
        var after = store.Get<NpcObjectiveRuntimeState>(id).Value;
        Assert.Equal(59, after.Objective!.Value.RemainingTicks);
        Assert.Equal(0, after.PendingTicks);
    }

    [Fact]
    public void MissingFocus_FailsOpen()
    {
        var (store, id, system, _) = Build(
            Needs.Fresh, NpcSimulationLevel.Detailed, focus: null, radiusCells: 0);
        Assert.True(store.Set(id, new Location(new WorldPosition(100, 100))).IsSuccess);

        var result = Execute(system, TimeSpan.FromTicks(166_667));

        Assert.Equal(SystemExecutionStatus.Completed, result.Status);
        Assert.Equal(59, store.Get<NpcObjectiveRuntimeState>(id).Value.Objective!.Value.RemainingTicks);
    }

    [Fact]
    public void MissingNeeds_IsRefusedWithoutChangingTheRuntimeState()
    {
        var store = new EntityStore();
        var id = store.Create().Value;
        var initial = NpcObjectiveRuntimeState.Create(NpcSimulationLevel.Detailed);
        Assert.True(store.Set(id, initial).IsSuccess);
        var system = new NpcObjectiveSystem(store, new NeedsSystem(store));

        var result = Execute(system, TimeSpan.FromSeconds(1));

        Assert.Equal(SystemExecutionStatus.Failed, result.Status);
        Assert.Equal(initial, store.Get<NpcObjectiveRuntimeState>(id).Value);
    }

    [Fact]
    public void RefusedOwnerCommand_DoesNotAdvanceTheObjective()
    {
        var store = new EntityStore();
        var id = store.Create().Value;
        var initialNeeds = new Needs(70, 30);
        var initial = NpcObjectiveRuntimeState.Create(NpcSimulationLevel.Detailed);
        Assert.True(store.Set(id, initialNeeds).IsSuccess);
        Assert.True(store.Set(id, initial).IsSuccess);
        var system = new NpcObjectiveSystem(store, new FailingNeedsOwner());

        var result = Execute(system, TimeSpan.FromSeconds(1));

        Assert.Equal(SystemExecutionStatus.Failed, result.Status);
        Assert.Equal(initialNeeds, store.Get<Needs>(id).Value);
        Assert.Equal(initial, store.Get<NpcObjectiveRuntimeState>(id).Value);
    }

    [Fact]
    public void NeedsOwner_AppliesClampedEffectsAndRefusesInvalidBatchAtomically()
    {
        var store = new EntityStore();
        var id = store.Create().Value;
        Assert.True(store.Set(id, Needs.Fresh).IsSuccess);
        var owner = new NeedsSystem(store);

        var result = owner.ApplyCommands(id, [
            new NpcNeedsEffect(-50, 0),
            new NpcNeedsEffect(101, 0)
        ]);

        Assert.True(result.IsFailure);
        Assert.Equal(Needs.Fresh, store.Get<Needs>(id).Value);

        Assert.True(store.Set(id, new Needs(20, 80)).IsSuccess);
        var clamped = owner.ApplyCommands(id, [new NpcNeedsEffect(-50, 50)]);
        Assert.True(clamped.IsSuccess);
        Assert.Equal(new Needs(0, 100), store.Get<Needs>(id).Value);

        var version = store.StateVersion;
        var zero = owner.ApplyCommands(id, [new NpcNeedsEffect(0, 0)]);
        Assert.True(zero.IsSuccess);
        Assert.Equal(version, store.StateVersion);
    }

    private static (EntityStore Store, EntityId Id, NpcObjectiveSystem System,
        RecordingNeedsOwner Owner) Build(
            Needs needs, NpcSimulationLevel level,
            EntityId? focus = null, long radiusCells = long.MaxValue)
    {
        var store = new EntityStore();
        var id = store.Create().Value;
        Assert.True(store.Set(id, needs).IsSuccess);
        Assert.True(store.Set(id, new Location(new WorldPosition(0, 0))).IsSuccess);
        Assert.True(store.Set(id, NpcObjectiveRuntimeState.Create(level)).IsSuccess);
        var owner = new RecordingNeedsOwner(store);
        var system = new NpcObjectiveSystem(
            store, owner, focus: focus, radiusCells: radiusCells);
        return (store, id, system, owner);
    }

    private static (Needs Needs, NpcObjective? Objective) RunFor(
        int engineSteps, NpcSimulationLevel level)
    {
        var (store, id, system, _) = Build(
            new Needs(70, 100), level);
        for (var step = 0; step < engineSteps; step++)
            Assert.Equal(SystemExecutionStatus.Completed,
                Execute(system, TimeSpan.FromTicks(166_667)).Status);
        return (store.Get<Needs>(id).Value,
            store.Get<NpcObjectiveRuntimeState>(id).Value.Objective);
    }

    private static SystemExecutionResult Execute(
        NpcObjectiveSystem system, TimeSpan delta)
        => system.Execute(new SimulationStepContext(
            SessionId.New(), 0, new SimulationInstant(0),
            new SimulationDuration(delta.Ticks)));

    private sealed class RecordingNeedsOwner : INpcNeedsCommandOwner
    {
        private readonly NeedsSystem _inner;
        public List<IReadOnlyList<NpcNeedsEffect>> Batches { get; } = [];

        public RecordingNeedsOwner(EntityStore store) => _inner = new NeedsSystem(store);

        public Result<Needs> ApplyCommands(
            EntityId entity, IReadOnlyList<NpcNeedsEffect> effects)
        {
            Batches.Add(effects.ToArray());
            return _inner.ApplyCommands(entity, effects);
        }
    }

    private sealed class FailingNeedsOwner : INpcNeedsCommandOwner
    {
        public Result<Needs> ApplyCommands(
            EntityId entity, IReadOnlyList<NpcNeedsEffect> effects)
            => Result<Needs>.Failure(new Error(
                "test.owner_refused", "Refused by test", ErrorSeverity.Error));
    }
}
