using Libert.Core.Identity;
using Libert.Economy;
using Xunit;

namespace Libert.Economy.Tests;

/// <summary>
/// What a gathered node looks like once saved: the item and what is left, with the
/// rules re-checked on the way in. A node holding nothing would be a ghost bush.
/// </summary>
public sealed class ResourceNodeCodecTests
{
    private static readonly ContentId Fruit = ContentId.Parse("prehistoire.item.fruit");

    [Fact]
    public void ANodeSurvivesTheRoundTrip()
    {
        var codec = new ResourceNodeCodec();
        var node = new ResourceNode(Fruit, 7);

        var read = codec.Read(codec.Write(node));

        Assert.True(read.IsSuccess, read.Error?.Message);
        Assert.Equal(node.Item, read.Value.Item);
        Assert.Equal(node.Quantity, read.Value.Quantity);
        // The capacity is always written, so a node that had none comes back holding
        // exactly what it carries: nothing can be added, which is what it meant.
        Assert.Equal(node.FullCapacity, read.Value.FullCapacity);
        Assert.Equal("economy.resource_node", codec.Key.Value);
    }

    [Fact]
    public void ACapacityIsReadBack_AndCannotBeBelowWhatTheNodeHolds()
    {
        var codec = new ResourceNodeCodec();
        var node = new ResourceNode(Fruit, 2, 5);

        var read = codec.Read(codec.Write(node));
        Assert.True(read.IsSuccess, read.Error?.Message);
        Assert.Equal(5, read.Value.FullCapacity);
        Assert.False(read.Value.IsFull);

        var broken = codec.Read(
            "{\"item\":\"prehistoire.item.fruit\",\"quantity\":4,\"capacity\":2}");
        Assert.True(broken.IsFailure);
        Assert.Equal("economy.invalid_resource_node", broken.Error?.Code);
    }

    [Theory]
    [InlineData("{\"item\":\"prehistoire.item.fruit\",\"quantity\":0}")]
    [InlineData("{\"item\":\"prehistoire.item.fruit\",\"quantity\":-2}")]
    [InlineData("{\"item\":\"prehistoire.item.fruit\",\"quantity\":1001}")]
    [InlineData("{\"item\":\"Pas Un Id\",\"quantity\":2}")]
    [InlineData("{\"item\":\"prehistoire.item.fruit\"}")]
    [InlineData("{\"quantity\":2}")]
    [InlineData("[]")]
    [InlineData("{ pas du json")]
    public void ABrokenNodeIsRefused(string json)
    {
        var read = new ResourceNodeCodec().Read(json);

        Assert.True(read.IsFailure);
        Assert.Equal("economy.invalid_resource_node", read.Error?.Code);
    }

    [Fact]
    public void WritingANodeWithNothingLeft_IsRefused()
    {
        var codec = new ResourceNodeCodec();

        Assert.Throws<InvalidOperationException>(
            () => codec.Write(new ResourceNode(Fruit, 0)));
        Assert.Throws<InvalidOperationException>(
            () => codec.Write(new ResourceNode(Fruit, ResourceNode.MaxQuantity + 1)));
    }
}
