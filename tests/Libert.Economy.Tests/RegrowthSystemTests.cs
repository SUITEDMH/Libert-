using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Economy;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;
using Xunit;

namespace Libert.Economy.Tests;

/// <summary>
/// The ground filling up again: one unit per run, never past the capacity, and never
/// on a node that was picked clean and removed. The refusals are the interesting part,
/// because a node that grows back from nothing would make the world a well.
/// </summary>
public sealed class RegrowthSystemTests
{
    private static readonly ContentId Fruit = ContentId.Parse("prehistoire.item.fruit");

    private static (EntityStore Store, EntityId Node, RegrowthSystem System) Ground(
        int quantity, int capacity = 0)
    {
        var store = new EntityStore();
        var node = store.Create();
        Assert.True(node.IsSuccess);
        Assert.True(store.Set(node.Value,
            new ResourceNode(Fruit, quantity, capacity)).IsSuccess);
        return (store, node.Value, new RegrowthSystem(store));
    }

    private static SystemExecutionResult Run(RegrowthSystem system)
        => system.Execute(new SimulationStepContext());

    [Fact]
    public void OneRun_AddsOneUnit()
    {
        var (store, node, system) = Ground(quantity: 1, capacity: 3);

        Run(system);

        Assert.Equal(2, Harvesting.Remaining(store, node));
    }

    [Fact]
    public void RunsStopAtTheCapacity()
    {
        var (store, node, system) = Ground(quantity: 1, capacity: 2);

        for (var run = 0; run < 10; run++)
            Run(system);

        Assert.Equal(2, Harvesting.Remaining(store, node));
    }

    [Fact]
    public void ANodeWithoutCapacity_CannotGrowAtAll()
    {
        var (store, node, system) = Ground(quantity: 3);

        Run(system);

        Assert.Equal(3, Harvesting.Remaining(store, node));
    }

    /// <summary>
    /// The rule in play: a bush taken to the last unit is gone from the store, so
    /// nothing can grow back there. The ground stays bare.
    /// </summary>
    [Fact]
    public void ANodePickedClean_DoesNotComeBack()
    {
        var (store, node, system) = Ground(quantity: 1, capacity: 5);
        var player = store.Create();
        Assert.True(player.IsSuccess);
        Assert.True(Harvesting.Take(store, player.Value, node).IsSuccess);
        Assert.False(store.Contains(node));

        for (var run = 0; run < 5; run++)
            Run(system);

        Assert.False(store.Contains(node));
        Assert.Equal(1, Stocks.Quantity(store, player.Value, Fruit).Value);
    }

    [Fact]
    public void EntitiesThatAreNotNodes_AreLeftAlone()
    {
        var store = new EntityStore();
        var plain = store.Create();
        Assert.True(plain.IsSuccess);
        var system = new RegrowthSystem(store);

        Run(system);

        Assert.True(store.Contains(plain.Value));
    }

    [Fact]
    public void TheSystemAnnouncesItselfInTheSimulation()
    {
        var (_, _, system) = Ground(quantity: 1, capacity: 2);

        Assert.Equal("world.regrowth", system.Descriptor.Id.Value);
        Assert.Equal(RegrowthSystem.DefaultInterval, system.Descriptor.Interval);
    }
}
