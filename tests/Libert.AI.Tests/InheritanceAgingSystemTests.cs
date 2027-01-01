using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;
using Libert.Economy;
using Libert.Simulation.Systems;

namespace Libert.AI.Tests;

public sealed class InheritanceAgingSystemTests
{
    private static readonly ContentId Fruit =
        ContentId.Parse("prehistoire.item.fruit");

    [Fact]
    public void Execute_AutomaticSuccessionKeepsFamilyPatrimonyAndSettlesPersonalStock()
    {
        var store = new EntityStore();
        var head = CharacterFactory.Create(store, "Head",
            new SimulationInstant(0)).Value;
        var child = CharacterFactory.Create(store, "Child",
            new SimulationInstant(0)).Value;
        var family = Families.Create(store, "Dawn").Value;
        Assert.True(Families.Join(store, head, family, FamilyRole.Head).IsSuccess);
        Assert.True(Families.Join(store, child, family).IsSuccess);
        Assert.True(Lineage.AddParent(
            store, child, head, ParentKind.Biological).IsSuccess);
        Assert.True(Stocks.Add(store, head, family, Fruit, 4).IsSuccess);
        Assert.True(Stocks.Add(store, head, Fruit, 6).IsSuccess);
        Assert.True(store.Set(head, new VitalAttributes(0)).IsSuccess);
        var system = new AgingSystem(store, lifespanYears: 40);

        var result = system.Execute(new SimulationStepContext(
            SessionId.New(), 0, new SimulationInstant(Ages.TicksPerYear),
            new SimulationDuration(TimeSpan.TicksPerSecond)));

        Assert.Equal(SystemExecutionStatus.Completed, result.Status);
        Assert.True(result.PauseRequested);
        Assert.Equal(FamilyRole.Head,
            Families.Membership(store, child).Value.Role);
        Assert.Equal(FamilyRole.Member,
            Families.Membership(store, head).Value.Role);
        Assert.Equal(10, Stocks.Quantity(store, child, family, Fruit).Value);
        Assert.Equal(0, Stocks.Quantity(store, child, Fruit).Value);
        Assert.Equal(0, Stocks.Quantity(store, head, Fruit).Value);
        Assert.True(store.Get<InheritanceSettlement>(head).IsSuccess);
    }

    [Fact]
    public void Execute_DeathSettlesThePersonalStockAfterFamilyAuthority()
    {
        var store = new EntityStore();
        var head = CharacterFactory.Create(store, "Head",
            new SimulationInstant(0)).Value;
        var heir = CharacterFactory.Create(store, "Heir",
            new SimulationInstant(0)).Value;
        var family = Families.Create(store, "Dawn").Value;
        Assert.True(Families.Join(store, head, family, FamilyRole.Head).IsSuccess);
        Assert.True(Families.Join(store, heir, family).IsSuccess);
        Assert.True(Succession.Designate(store, family, heir,
            new SimulationInstant(0)).IsSuccess);
        Assert.True(Stocks.Add(store, head, Fruit, 6).IsSuccess);
        Assert.True(store.Set(head, new VitalAttributes(0)).IsSuccess);
        var system = new AgingSystem(store, lifespanYears: 40);

        var result = system.Execute(new SimulationStepContext(
            SessionId.New(), 0, new SimulationInstant(Ages.TicksPerYear),
            new SimulationDuration(TimeSpan.TicksPerSecond)));

        Assert.Equal(SystemExecutionStatus.Completed, result.Status);
        Assert.True(result.PauseRequested);
        Assert.Equal(FamilyRole.Head,
            Families.Membership(store, heir).Value.Role);
        Assert.Equal(6, Stocks.Quantity(store, heir, family, Fruit).Value);
        Assert.Equal(0, Stocks.Quantity(store, head, Fruit).Value);
        Assert.True(store.Get<InheritanceSettlement>(head).IsSuccess);
    }
}
