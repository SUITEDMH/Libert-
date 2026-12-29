using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Time;
using Libert.Simulation.Systems;

namespace Libert.AI.Tests;

public sealed class FamilySuccessionSystemTests
{
    private static readonly SimulationInstant BornAt = new(0);

    [Fact]
    public void Execute_HeadDeath_TransfersTheHeirAfterTheDeathEvent()
    {
        var (store, family, head, heir) = FamilyWithHead();
        Assert.True(Succession.Designate(store, family, heir, BornAt).IsSuccess);
        Assert.True(store.Set(head, new VitalAttributes(0)).IsSuccess);
        var dispatcher = new DomainEventDispatcher();
        var facts = new List<string>();
        using var deathSubscription = dispatcher.Subscribe<CharacterDied>(
            "test.death", 0, _ => facts.Add("death"));
        using var successionSubscription = dispatcher.Subscribe<FamilyHeadChanged>(
            "test.succession", 0, _ => facts.Add("succession"));
        var system = new AgingSystem(store, lifespanYears: 40, dispatcher);

        var result = system.Execute(Step(new SimulationInstant(Ages.TicksPerYear)));

        Assert.Equal(SystemExecutionStatus.Completed, result.Status);
        Assert.True(result.PauseRequested);
        Assert.Equal(FamilyRole.Member,
            Families.Membership(store, head).Value.Role);
        Assert.Equal(FamilyRole.Head,
            Families.Membership(store, heir).Value.Role);
        Assert.Null(Succession.Designation(store, family).Value);
        Assert.Empty(facts);
        Assert.Empty(dispatcher.DispatchPending());
        Assert.Equal(new[] { "death", "succession" }, facts);
        Assert.Equal(1, History.Entries(store, head).Value.Count(
            entry => entry.Kind == CharacterLife.DeathKind));
        Assert.Contains(History.Entries(store, heir).Value,
            entry => entry.Kind == Succession.HeadChangedKind);
    }

    [Fact]
    public void Execute_HeadDeathWithoutHeir_LeavesVacancyAndPublishesIt()
    {
        var (store, _, head, _) = FamilyWithHead();
        Assert.True(store.Set(head, new VitalAttributes(0)).IsSuccess);
        var dispatcher = new DomainEventDispatcher();
        FamilyHeadVacant? vacant = null;
        using var subscription = dispatcher.Subscribe<FamilyHeadVacant>(
            "test", 0, value => vacant = value);
        var system = new AgingSystem(store, lifespanYears: 40, dispatcher);

        var result = system.Execute(Step(new SimulationInstant(Ages.TicksPerYear)));

        Assert.True(result.PauseRequested);
        Assert.Equal(FamilyRole.Member,
            Families.Membership(store, head).Value.Role);
        Assert.Null(vacant);
        Assert.Empty(dispatcher.DispatchPending());
        Assert.NotNull(vacant);
        Assert.Equal(head, vacant!.PreviousHead);
    }

    [Fact]
    public void Execute_AlreadyDeadHeadOnRestore_ResolvesWithoutAnotherDeath()
    {
        var (store, family, head, heir) = FamilyWithHead();
        Assert.True(Succession.Designate(store, family, heir, BornAt).IsSuccess);
        Assert.True(History.Add(store, head, BornAt,
            CharacterLife.DeathKind).IsSuccess);
        Assert.True(store.Set(head, new VitalAttributes(100)).IsSuccess);
        var system = new AgingSystem(store, lifespanYears: 40);

        var result = system.Execute(Step(new SimulationInstant(Ages.TicksPerYear)));

        Assert.Equal(SystemExecutionStatus.Completed, result.Status);
        Assert.False(result.PauseRequested);
        Assert.Equal(0, store.Get<VitalAttributes>(head).Value.Health);
        Assert.Equal(FamilyRole.Member,
            Families.Membership(store, head).Value.Role);
        Assert.Equal(FamilyRole.Head,
            Families.Membership(store, heir).Value.Role);
        Assert.Equal(1, History.Entries(store, head).Value.Count(
            entry => entry.Kind == CharacterLife.DeathKind));
    }

    private static (EntityStore Store, EntityId Family, EntityId Head, EntityId Heir)
        FamilyWithHead()
    {
        var store = new EntityStore();
        var head = CharacterFactory.Create(store, "Head", BornAt).Value;
        var heir = CharacterFactory.Create(store, "Heir", BornAt).Value;
        var family = Families.Create(store, "Dawn").Value;
        Assert.True(Families.Join(store, head, family, FamilyRole.Head).IsSuccess);
        Assert.True(Families.Join(store, heir, family).IsSuccess);
        return (store, family, head, heir);
    }

    private static SimulationStepContext Step(SimulationInstant instant)
        => new(SessionId.New(), 0, instant,
            new SimulationDuration(TimeSpan.TicksPerSecond));
}
