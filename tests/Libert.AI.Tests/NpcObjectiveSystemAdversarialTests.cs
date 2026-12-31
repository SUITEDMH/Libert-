using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;
using Libert.Simulation.Systems;
using Libert.World;

namespace Libert.AI.Tests;

public sealed class NpcObjectiveSystemAdversarialTests
{
    [Fact]
    public void DeterministicSweep_MatchesThePureReferenceAtEveryLevelBoundary()
    {
        Needs[] needs =
        [
            new(0, 100), new(70, 100), new(70, 30), new(0, 30)
        ];
        int[] engineSteps = [1, 4, 59, 60, 61, 240, 500, 1_100];

        foreach (var initialNeeds in needs)
        foreach (var level in Enum.GetValues<NpcSimulationLevel>())
        foreach (var steps in engineSteps)
        {
            var store = new EntityStore();
            var id = store.Create().Value;
            Assert.True(store.Set(id, initialNeeds).IsSuccess);
            Assert.True(store.Set(id, new Location(new WorldPosition(0, 0))).IsSuccess);
            Assert.True(store.Set(id,
                NpcObjectiveRuntimeState.Create(level)).IsSuccess);
            var needsOwner = new NeedsSystem(store);
            var system = new NpcObjectiveSystem(store, needsOwner);

            for (var step = 0; step < steps; step++)
            {
                var result = system.Execute(new SimulationStepContext(
                    SessionId.New(), step, new SimulationInstant(step),
                    new SimulationDuration(166_667)));
                Assert.Equal(SystemExecutionStatus.Completed, result.Status);
            }

            var totalNumerator = (Int128)steps * 166_667
                * NpcSimulationCadence.TicksPerSecond;
            var totalLogical = (long)(totalNumerator / TimeSpan.TicksPerSecond);
            var batch = NpcSimulationCadence.For(level);
            var consumed = totalLogical - totalLogical % batch;
            var expected = NpcObjectiveTransition.Advance(
                NpcObjectiveState.Initial(initialNeeds), consumed,
                NpcHabitCatalog.Default);
            Assert.True(expected.IsSuccess);

            var actualNeeds = store.Get<Needs>(id).Value;
            var actualRuntime = store.Get<NpcObjectiveRuntimeState>(id).Value;
            Assert.Equal(expected.Value.Needs, actualNeeds);
            Assert.Equal(expected.Value.Objective, actualRuntime.Objective);
            Assert.Equal(totalLogical % batch, actualRuntime.PendingTicks);
            Assert.Equal((long)(totalNumerator % TimeSpan.TicksPerSecond),
                actualRuntime.EngineRemainder);
        }
    }

    [Fact]
    public void InvalidProjectedState_IsRefusedWithoutMutation()
    {
        var cases = new (Needs Needs, NpcObjective? Objective, string Code)[]
        {
            (Needs.Fresh,
                new NpcObjective(NpcObjectiveKind.Wander, null, null, 4, 3),
                "ai.npc_objective_needs_invalid"),
            (new Needs(-1, 50), null, "ai.npc_needs_invalid"),
            (Needs.Fresh,
                new NpcObjective(
                    NpcObjectiveKind.Wander, ContentId.Parse("npc.habit.missing"),
                    null, 4, 3),
                "ai.npc_habit_unknown")
        };

        foreach (var test in cases)
        {
            var store = new EntityStore();
            var id = store.Create().Value;
            Assert.True(store.Set(id, test.Needs).IsSuccess);
            Assert.True(store.Set(id, new Location(new WorldPosition(0, 0))).IsSuccess);
            var initial = new NpcObjectiveRuntimeState(
                test.Objective, NpcSimulationLevel.Detailed, 0, 0);
            Assert.True(store.Set(id, initial).IsSuccess);
            var system = new NpcObjectiveSystem(store, new NeedsSystem(store));

            var result = system.Execute(new SimulationStepContext(
                SessionId.New(), 0, new SimulationInstant(0),
                new SimulationDuration(166_667)));

            Assert.Equal(SystemExecutionStatus.Failed, result.Status);
            Assert.Equal(test.Code, result.Error?.Code);
            Assert.Equal(test.Needs, store.Get<Needs>(id).Value);
            Assert.Equal(initial, store.Get<NpcObjectiveRuntimeState>(id).Value);
        }
    }

    [Theory]
    [InlineData(NpcSimulationLevel.Detailed, NpcSimulationLevel.Intermediate)]
    [InlineData(NpcSimulationLevel.Intermediate, NpcSimulationLevel.Detailed)]
    [InlineData(NpcSimulationLevel.Intermediate, NpcSimulationLevel.Aggregated)]
    [InlineData(NpcSimulationLevel.Aggregated, NpcSimulationLevel.Intermediate)]
    [InlineData(NpcSimulationLevel.Detailed, NpcSimulationLevel.Aggregated)]
    [InlineData(NpcSimulationLevel.Aggregated, NpcSimulationLevel.Detailed)]
    public void LevelTransitions_PreserveExactLogicalTime(
        NpcSimulationLevel initialLevel, NpcSimulationLevel nextLevel)
    {
        var store = new EntityStore();
        var focus = store.Create().Value;
        Assert.True(store.Set(focus, new Location(new WorldPosition(0, 0))).IsSuccess);
        var id = store.Create().Value;
        var initialNeeds = new Needs(70, 30);
        Assert.True(store.Set(id, initialNeeds).IsSuccess);
        Assert.True(store.Set(id, new Location(new WorldPosition(0, 0))).IsSuccess);
        Assert.True(store.Set(id,
            NpcObjectiveRuntimeState.Create(initialLevel)).IsSuccess);
        var selected = initialLevel;
        var system = new NpcObjectiveSystem(
            store, new NeedsSystem(store), focus: focus, radiusCells: 12,
            levelProvider: (_, _, _) => selected);
        const long engineStep = 166_667;
        var expectedState = NpcObjectiveState.Initial(initialNeeds);
        var expectedPending = 0L;
        var expectedRemainder = 0L;

        for (var step = 0; step < 250; step++)
        {
            if (step == 61)
                selected = nextLevel;
            var result = system.Execute(new SimulationStepContext(
                SessionId.New(), step, new SimulationInstant(step),
                new SimulationDuration(engineStep)));
            Assert.Equal(SystemExecutionStatus.Completed, result.Status);

            var converted = NpcSimulationTimeAdapter.Convert(
                new SimulationDuration(engineStep), expectedRemainder);
            Assert.True(converted.IsSuccess);
            expectedRemainder = converted.Value.Remainder;
            for (var logicalTick = 0;
                logicalTick < converted.Value.LogicalTicks;
                logicalTick++)
            {
                expectedPending++;
                var batch = NpcSimulationCadence.For(selected);
                while (expectedPending >= batch)
                {
                    expectedPending -= batch;
                    var advanced = NpcObjectiveTransition.Advance(
                        expectedState, batch, NpcHabitCatalog.Default);
                    Assert.True(advanced.IsSuccess);
                    expectedState = advanced.Value;
                }
            }

            var runtime = store.Get<NpcObjectiveRuntimeState>(id).Value;
            Assert.Equal(selected, runtime.Level);
            Assert.Equal(expectedPending, runtime.PendingTicks);
            Assert.Equal(expectedRemainder, runtime.EngineRemainder);
            Assert.Equal(expectedState.Objective, runtime.Objective);
            Assert.Equal(expectedState.Needs, store.Get<Needs>(id).Value);
        }
    }

    [Fact]
    public void ExtremeCommandDurations_AreRefusedWithoutMutation()
    {
        var initial = NpcObjectiveState.Initial(Needs.Fresh);
        var pure = NpcObjectiveTransition.AdvanceWithEffects(
            initial, long.MaxValue, NpcHabitCatalog.Default);
        Assert.True(pure.IsFailure);
        Assert.Equal("ai.npc_command_duration_too_large", pure.Error?.Code);

        var store = new EntityStore();
        var id = store.Create().Value;
        var runtime = NpcObjectiveRuntimeState.Create(NpcSimulationLevel.Detailed);
        Assert.True(store.Set(id, Needs.Fresh).IsSuccess);
        Assert.True(store.Set(id, runtime).IsSuccess);
        var system = new NpcObjectiveSystem(store, new NeedsSystem(store));
        var result = system.Execute(new SimulationStepContext(
            SessionId.New(), 0, new SimulationInstant(0),
            new SimulationDuration(long.MaxValue)));

        Assert.Equal(SystemExecutionStatus.Failed, result.Status);
        Assert.Equal("ai.npc_runtime_duration_too_large", result.Error?.Code);
        Assert.Equal(Needs.Fresh, store.Get<Needs>(id).Value);
        Assert.Equal(runtime, store.Get<NpcObjectiveRuntimeState>(id).Value);
    }
}
