using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Simulation.Systems;
using Xunit;

namespace Libert.Economy.Tests;

/// <summary>Adversarial coverage for resource nodes held directly in a store.</summary>
public sealed class ResourceNodeHardeningTests
{
    private static readonly ContentId Fruit =
        ContentId.Parse("prehistoire.item.fruit");

    [Theory]
    [InlineData(0, 5)]
    [InlineData(-2, 5)]
    [InlineData(2, -1)]
    [InlineData(5, 2)]
    [InlineData(1001, 1001)]
    public void Harvesting_InvalidNode_IsRefusedWithoutMutation(int quantity, int capacity)
    {
        var (store, player, node, invalid) = Node(quantity, capacity);
        var version = store.StateVersion;

        var result = Harvesting.Take(store, player, node);

        Assert.True(result.IsFailure);
        Assert.Equal("economy.invalid_resource_node", result.Error?.Code);
        Assert.Equal(invalid, store.Get<ResourceNode>(node).Value);
        Assert.Equal(0, Stocks.Quantity(store, player, Fruit).Value);
        Assert.Equal(version, store.StateVersion);
    }

    [Fact]
    public void Harvesting_InvalidItem_IsRefusedWithoutMutation()
    {
        var (store, player, node, invalid) = Node(1, 2, default(ContentId));
        var version = store.StateVersion;

        var result = Harvesting.Take(store, player, node);

        Assert.True(result.IsFailure);
        Assert.Equal("economy.invalid_resource_node", result.Error?.Code);
        Assert.Equal(invalid, store.Get<ResourceNode>(node).Value);
        Assert.Equal(version, store.StateVersion);
    }

    [Theory]
    [InlineData(0, 5)]
    [InlineData(-2, 5)]
    [InlineData(2, -1)]
    [InlineData(5, 2)]
    [InlineData(1001, 1001)]
    public void Regrowth_InvalidNode_IsFailedWithoutMutation(int quantity, int capacity)
    {
        var (store, _, node, invalid) = Node(quantity, capacity);
        var system = new RegrowthSystem(store);
        var version = store.StateVersion;

        var result = system.Execute(new SimulationStepContext());

        Assert.Equal(SystemExecutionStatus.Failed, result.Status);
        Assert.Equal("economy.invalid_resource_node", result.Error?.Code);
        Assert.Equal(invalid, store.Get<ResourceNode>(node).Value);
        Assert.Equal(version, store.StateVersion);
    }

    [Fact]
    public void Regrowth_InvalidItem_IsFailedWithoutMutation()
    {
        var (store, _, node, invalid) = Node(1, 2, default(ContentId));
        var system = new RegrowthSystem(store);
        var version = store.StateVersion;

        var result = system.Execute(new SimulationStepContext());

        Assert.Equal(SystemExecutionStatus.Failed, result.Status);
        Assert.Equal("economy.invalid_resource_node", result.Error?.Code);
        Assert.Equal(invalid, store.Get<ResourceNode>(node).Value);
        Assert.Equal(version, store.StateVersion);
    }

    [Fact]
    public void Regrowth_InvalidNode_DoesNotGrowOtherNodes()
    {
        var store = new EntityStore();
        var valid = store.Create().Value;
        var invalidNode = store.Create().Value;
        var validComponent = new ResourceNode(Fruit, 1, 3);
        var invalidComponent = new ResourceNode(Fruit, 0, 5);
        Assert.True(store.Set(valid, validComponent).IsSuccess);
        Assert.True(store.Set(invalidNode, invalidComponent).IsSuccess);
        var system = new RegrowthSystem(store);
        var version = store.StateVersion;

        var result = system.Execute(new SimulationStepContext());

        Assert.Equal(SystemExecutionStatus.Failed, result.Status);
        Assert.Equal("economy.invalid_resource_node", result.Error?.Code);
        Assert.Equal(validComponent, store.Get<ResourceNode>(valid).Value);
        Assert.Equal(invalidComponent, store.Get<ResourceNode>(invalidNode).Value);
        Assert.Equal(version, store.StateVersion);
    }

    private static (EntityStore Store, EntityId Player, EntityId Node,
        ResourceNode Component) Node(int quantity, int capacity, ContentId? item = null)
    {
        var store = new EntityStore();
        var player = store.Create().Value;
        var node = store.Create().Value;
        var component = new ResourceNode(item ?? Fruit, quantity, capacity);
        Assert.True(store.Set(node, component).IsSuccess);
        return (store, player, node, component);
    }
}
