using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;
using Libert.Simulation.Systems;

namespace Libert.AI.Tests;

/// <summary>
/// The life-cycle rules: the era's lifespan kills once, a zero health
/// without a fact dies too, a recorded death is final (health pinned at
/// zero, no second fact), and one crossing asks for the pause.
/// </summary>
public sealed class AgingSystemTests
{
    [Fact]
    public void Execute_AYoungCharacter_SurvivesWithTheirHealth()
    {
        var store = new EntityStore();
        var id = CharacterFactory.Create(store, "Young",
            new SimulationInstant(0)).Value;
        var system = new AgingSystem(store, lifespanYears: 40);

        var result = system.Execute(Step(new SimulationInstant(
            10L * Ages.TicksPerYear)));

        Assert.Equal(SystemExecutionStatus.Completed, result.Status);
        Assert.Equal(VitalAttributes.MaxHealth,
            store.Get<VitalAttributes>(id).Value.Health);
        Assert.Empty(History.Entries(store, id).Value);
    }

    [Fact]
    public void Execute_PastTheLifespan_DiesOnceAndPauses()
    {
        var store = new EntityStore();
        var id = CharacterFactory.Create(store, "Old",
            new SimulationInstant(0)).Value;
        var system = new AgingSystem(store, lifespanYears: 40);
        var oldAge = new SimulationInstant(41L * Ages.TicksPerYear);

        var first = system.Execute(Step(oldAge));
        Assert.Equal(SystemExecutionStatus.Completed, first.Status);
        Assert.True(first.PauseRequested);
        Assert.Equal(0, store.Get<VitalAttributes>(id).Value.Health);
        var facts = History.Entries(store, id).Value;
        Assert.Single(facts);
        Assert.Equal(AgingSystem.DeathKind, facts[0].Kind);

        // The second run over the same corpse neither re-asks the pause
        // nor records a second fact.
        var second = system.Execute(Step(oldAge));
        Assert.Equal(SystemExecutionStatus.Completed, second.Status);
        Assert.False(second.PauseRequested);
        Assert.Single(History.Entries(store, id).Value);
    }

    [Fact]
    public void Execute_AZeroHealthWithoutAFact_DiesToo()
    {
        var store = new EntityStore();
        var id = CharacterFactory.Create(store, "Fading",
            new SimulationInstant(0), health: 0).Value;
        var system = new AgingSystem(store, lifespanYears: 40);

        var result = system.Execute(Step(new SimulationInstant(
            Ages.TicksPerYear)));

        Assert.Equal(SystemExecutionStatus.Completed, result.Status);
        Assert.True(result.PauseRequested);
        Assert.Single(History.Entries(store, id).Value);
        Assert.Equal(AgingSystem.DeathKind,
            History.Entries(store, id).Value[0].Kind);
    }

    [Fact]
    public void Execute_ARecordedDeath_NeverRevives()
    {
        var store = new EntityStore();
        var id = CharacterFactory.Create(store, "Gone",
            new SimulationInstant(0)).Value;
        Assert.True(History.Add(store, id, new SimulationInstant(0),
            AgingSystem.DeathKind).IsSuccess);
        Assert.True(store.Set(id, new VitalAttributes(50)).IsSuccess);
        var system = new AgingSystem(store, lifespanYears: 40);

        var result = system.Execute(Step(new SimulationInstant(
            Ages.TicksPerYear)));

        Assert.Equal(SystemExecutionStatus.Completed, result.Status);
        Assert.Equal(0, store.Get<VitalAttributes>(id).Value.Health);
        Assert.Single(History.Entries(store, id).Value);
    }

    [Fact]
    public void Constructor_ALifespanBelowOneYear_IsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new AgingSystem(new EntityStore(), lifespanYears: 0));
    }

    private static SimulationStepContext Step(SimulationInstant instant)
        => new(SessionId.New(), 0, instant,
            new SimulationDuration(TimeSpan.TicksPerSecond));
}

/// <summary>The death fact also travels on the domain dispatcher.</summary>
public sealed class DeathEventTests
{
    [Fact]
    public void Execute_WithADispatcher_QueuesTheDeathForTheSubscribers()
    {
        var store = new EntityStore();
        var id = CharacterFactory.Create(store, "Old",
            new SimulationInstant(0)).Value;
        var dispatcher = new Libert.Core.Messaging.DomainEventDispatcher();
        CharacterDied? heard = null;
        using var subscription = dispatcher.Subscribe<CharacterDied>(
            "test", 0, died => heard = died);
        var system = new AgingSystem(store, lifespanYears: 40, dispatcher);
        var oldAge = new SimulationInstant(41L * Ages.TicksPerYear);

        var result = system.Execute(new SimulationStepContext(
            SessionId.New(), 0, oldAge,
            new SimulationDuration(TimeSpan.TicksPerSecond)));

        Assert.Equal(SystemExecutionStatus.Completed, result.Status);
        Assert.True(result.PauseRequested);
        Assert.Null(heard);
        Assert.Empty(dispatcher.DispatchPending());
        Assert.NotNull(heard);
        Assert.Equal("Old", heard!.Name);
        Assert.Equal(41, heard.AgeYears);
    }
}
