using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;
using Libert.Simulation.Systems;
using Libert.World;

namespace Libert.AI.Tests;

public sealed class NpcCanonicalSimulationTests
{
    [Fact]
    public void Memory_AppendsRepeatedHabitsAndRanksOneBestEntryPerHabit()
    {
        var habitA = Habit("npc.habit.a", NpcObjectiveKind.Wander, priority: 2);
        var habitB = Habit("npc.habit.b", NpcObjectiveKind.Wander, priority: 2);
        var catalog = NpcHabitCatalog.TryCreate([habitB, habitA]).Value;
        var memory = NpcMemory.Empty.Append(habitA.Id, 0).Value;
        memory = memory.Append(habitA.Id, 100).Value;
        memory = memory.Append(habitB.Id, 100, importance: 80, utility: 70).Value;

        Assert.Equal(3, memory.Entries.Length);
        Assert.Equal([1, 2, 3], memory.Entries.Select(entry => entry.Sequence));
        Assert.Equal(250, NpcMemoryRanking.Score(memory.Entries[0], nowTicks: 0));
        Assert.Equal(150, NpcMemoryRanking.Score(memory.Entries[0], nowTicks: 3600));

        var ranked = NpcMemoryRanking.Rank(memory, catalog, nowTicks: 100);
        Assert.Equal(2, ranked.Count);
        Assert.Equal(habitB.Id, ranked[0].HabitId);
        Assert.Single(ranked, item => item.HabitId == habitA.Id);
    }

    [Fact]
    public void MemoryCodec_RoundTripsAndRejectsNonMonotonicSequences()
    {
        var codec = new NpcMemoryCodec();
        var memory = NpcMemory.Empty.Append(
            ContentId.Parse("npc.habit.eat"), 12, importance: 70, utility: 60).Value;
        var read = codec.Read(codec.Write(memory));
        Assert.True(read.IsSuccess, read.Error?.Message);
        Assert.Equal(memory.Entries.ToArray(), read.Value.Entries.ToArray());

        var invalid = codec.Write(memory).Replace("\"sequence\":1", "\"sequence\":0");
        Assert.True(codec.Read(invalid).IsFailure);
    }

    [Fact]
    public void CanonicalSecond_DecaysOnceAndRecordsCompletedHabit()
    {
        var (store, id, system, needs) = CanonicalStore(new Needs(70, 100));
        var result = Execute(system, TimeSpan.FromSeconds(1));

        Assert.Equal(SystemExecutionStatus.Completed, result.Status);
        Assert.Equal(new Needs(21, 99), store.Get<Needs>(id).Value);
        Assert.Equal(60, store.Get<NpcCanonicalSimulation>(id).Value.LogicalTicks);
        var memory = store.Get<NpcMemory>(id).Value;
        var entry = Assert.Single(memory.Entries);
        Assert.Equal(ContentId.Parse("npc.habit.eat"), entry.HabitId);
        Assert.Equal(60, entry.RecordedAtTicks);
        Assert.Equal(50, entry.Importance);
        Assert.Equal(50, entry.Utility);

        // The scheduled needs system must not decay this canonical entity again.
        Assert.Equal(SystemExecutionStatus.Completed, needs.Execute(default).Status);
        Assert.Equal(new Needs(21, 99), store.Get<Needs>(id).Value);
    }

    [Fact]
    public void FrozenCanonicalTime_DoesNotAccumulateOrDecay()
    {
        var store = new EntityStore();
        var focus = store.Create().Value;
        Assert.True(store.Set(focus, new Location(new WorldPosition(0, 0))).IsSuccess);
        var (npcStore, id, _, _) = CanonicalStore(Needs.Fresh, store);
        Assert.True(npcStore.Set(id, new Location(new WorldPosition(10, 0))).IsSuccess);
        var system = new NpcObjectiveSystem(
            npcStore, new NeedsSystem(npcStore), focus: focus, radiusCells: 1);
        var initialRuntime = npcStore.Get<NpcObjectiveRuntimeState>(id).Value;

        Assert.Equal(SystemExecutionStatus.Completed,
            Execute(system, TimeSpan.FromSeconds(1)).Status);
        Assert.Equal(Needs.Fresh, npcStore.Get<Needs>(id).Value);
        Assert.Equal(initialRuntime, npcStore.Get<NpcObjectiveRuntimeState>(id).Value);
        Assert.Equal(0, npcStore.Get<NpcCanonicalSimulation>(id).Value.LogicalTicks);
        Assert.Empty(npcStore.Get<NpcMemory>(id).Value.Entries);

        Assert.True(npcStore.Set(id, new Location(new WorldPosition(0, 0))).IsSuccess);
        Assert.Equal(SystemExecutionStatus.Completed,
            Execute(system, TimeSpan.FromTicks(TimeSpan.TicksPerSecond / 2)).Status);
        Assert.Equal(30, npcStore.Get<NpcObjectiveRuntimeState>(id).Value.PendingTicks);
        Assert.Equal(Needs.Fresh, npcStore.Get<Needs>(id).Value);
    }

    [Fact]
    public void CanonicalLevels_HaveFullStateParityAfterTheSameLogicalDuration()
    {
        var detailed = RunCanonical(NpcSimulationLevel.Detailed);
        var intermediate = RunCanonical(NpcSimulationLevel.Intermediate);
        var aggregated = RunCanonical(NpcSimulationLevel.Aggregated);

        Assert.Equal(detailed.Needs, intermediate.Needs);
        Assert.Equal(detailed.Needs, aggregated.Needs);
        Assert.Equal(detailed.Objective, intermediate.Objective);
        Assert.Equal(detailed.Objective, aggregated.Objective);
        Assert.Equal(detailed.Memory.Entries.ToArray(), intermediate.Memory.Entries.ToArray());
        Assert.Equal(detailed.Memory.Entries.ToArray(), aggregated.Memory.Entries.ToArray());
        Assert.Equal(detailed.Career.Experience.ToArray(), intermediate.Career.Experience.ToArray());
        Assert.Equal(detailed.Career.Experience.ToArray(), aggregated.Career.Experience.ToArray());
        Assert.Equal(detailed.Skills.Levels.ToArray(), intermediate.Skills.Levels.ToArray());
        Assert.Equal(detailed.Skills.Levels.ToArray(), aggregated.Skills.Levels.ToArray());
    }

    [Fact]
    public void RelationBonus_UsesOutgoingUniqueDefinitionAndIsReadOnly()
    {
        var store = new EntityStore();
        var definition = ContentId.Parse("test.character.target");
        var target = store.Create(definition).Value;
        var npc = store.Create().Value;
        Assert.True(store.Set(npc, new SocialRelations(
            [new RelationLink(target, RelationKind.Friend, 80)])).IsSuccess);
        var habit = new NpcHabit(
            ContentId.Parse("npc.habit.help"), NpcObjectiveKind.Wander, 4, null, 0, 0,
            RelationTarget: definition, RelationKind: RelationKind.Friend, RelationWeight: 50);
        var before = store.Get<SocialRelations>(npc).Value;

        Assert.Equal(40, NpcRelationBonus.Calculate(store, npc, habit));
        Assert.Equal(before.Links.ToArray(), store.Get<SocialRelations>(npc).Value.Links.ToArray());

        var duplicate = store.Create(definition).Value;
        Assert.NotEqual(target, duplicate);
        Assert.Equal(0, NpcRelationBonus.Calculate(store, npc, habit));
    }

    [Fact]
    public void CanonicalLevelProvider_UpdatesProjectionMetadataWithoutAdvancingTime()
    {
        var (store, id, _, _) = CanonicalStore(new Needs(20, 80));
        var focus = store.Create().Value;
        Assert.True(store.Set(focus, new Location(new WorldPosition(0, 0))).IsSuccess);
        var system = new NpcObjectiveSystem(
            store, new NeedsSystem(store), focus: focus,
            levelProvider: (_, _, _) => NpcSimulationLevel.Aggregated);

        var result = Execute(system, TimeSpan.FromTicks(TimeSpan.TicksPerSecond / 2));

        Assert.Equal(SystemExecutionStatus.Completed, result.Status);
        var runtime = store.Get<NpcObjectiveRuntimeState>(id).Value;
        Assert.Equal(NpcSimulationLevel.Aggregated, runtime.Level);
        Assert.Equal(30, runtime.PendingTicks);
        Assert.Equal(new Needs(20, 80), store.Get<Needs>(id).Value);
        Assert.Equal(0, store.Get<NpcCanonicalSimulation>(id).Value.LogicalTicks);
        Assert.Empty(store.Get<NpcMemory>(id).Value.Entries);
    }

    [Fact]
    public void CanonicalMemoryFailure_DoesNotPartiallyWriteTheCanonicalState()
    {
        var (store, id, system, _) = CanonicalStore(new Needs(20, 80));
        var habit = ContentId.Parse("npc.habit.wander");
        var memory = NpcMemory.Empty.Append(habit, 0).Value;
        memory = memory with
        {
            Entries = memory.Entries.SetItem(0,
                memory.Entries[0] with { Sequence = long.MaxValue })
        };
        Assert.True(store.Set(id, memory).IsSuccess);
        var objective = new NpcObjective(
            NpcObjectiveKind.Wander, habit, null, DurationTicks: 4, RemainingTicks: 1);
        var runtime = NpcObjectiveRuntimeState.Create(
            NpcSimulationLevel.Detailed, objective);
        Assert.True(store.Set(id, runtime).IsSuccess);
        var beforeNeeds = store.Get<Needs>(id).Value;
        var beforeClock = store.Get<NpcCanonicalSimulation>(id).Value;
        var beforeVersion = store.StateVersion;

        var result = Execute(system, TimeSpan.FromSeconds(1));

        Assert.Equal(SystemExecutionStatus.Failed, result.Status);
        Assert.Equal("ai.npc_memory_sequence_overflow", result.Error?.Code);
        Assert.Equal(beforeNeeds, store.Get<Needs>(id).Value);
        Assert.Equal(runtime, store.Get<NpcObjectiveRuntimeState>(id).Value);
        Assert.Equal(memory.Entries.ToArray(), store.Get<NpcMemory>(id).Value.Entries.ToArray());
        Assert.Equal(beforeClock, store.Get<NpcCanonicalSimulation>(id).Value);
        Assert.Equal(beforeVersion, store.StateVersion);
    }

    private static (EntityStore Store, EntityId Id, NpcObjectiveSystem System, NeedsSystem Needs)
        CanonicalStore(Needs needs, EntityStore? existing = null)
    {
        var store = existing ?? new EntityStore();
        var id = store.Create().Value;
        Assert.True(store.Set(id, needs).IsSuccess);
        Assert.True(store.Set(id, new Location(new WorldPosition(0, 0))).IsSuccess);
        Assert.True(store.Set(id, NpcObjectiveRuntimeState.Create(NpcSimulationLevel.Detailed)).IsSuccess);
        Assert.True(store.Set(id, NpcCanonicalSimulation.Create()).IsSuccess);
        Assert.True(store.Set(id, NpcMemory.Empty).IsSuccess);
        Assert.True(store.Set(id, CareerProgress.Empty).IsSuccess);
        Assert.True(store.Set(id, SkillSet.Empty).IsSuccess);
        var needsSystem = new NeedsSystem(store);
        return (store, id, new NpcObjectiveSystem(store, needsSystem), needsSystem);
    }

    private static (Needs Needs, NpcObjective? Objective, NpcMemory Memory,
        CareerProgress Career, SkillSet Skills) RunCanonical(NpcSimulationLevel level)
    {
        var (store, id, system, _) = CanonicalStore(new Needs(70, 100));
        Assert.True(store.Set(id, NpcObjectiveRuntimeState.Create(level)).IsSuccess);
        for (var second = 0; second < 4; second++)
            Assert.Equal(SystemExecutionStatus.Completed,
                Execute(system, TimeSpan.FromSeconds(1)).Status);
        return (store.Get<Needs>(id).Value,
            store.Get<NpcObjectiveRuntimeState>(id).Value.Objective,
            store.Get<NpcMemory>(id).Value,
            store.Get<CareerProgress>(id).Value,
            store.Get<SkillSet>(id).Value);
    }

    private static NpcHabit Habit(
        string id, NpcObjectiveKind kind, int priority = 0)
        => new(ContentId.Parse(id), kind, 4, null, 0, 0, priority);

    private static SystemExecutionResult Execute(
        NpcObjectiveSystem system, TimeSpan delta)
        => system.Execute(new SimulationStepContext(
            SessionId.New(), 0, SimulationInstant.Zero,
            new SimulationDuration(delta.Ticks)));
}
