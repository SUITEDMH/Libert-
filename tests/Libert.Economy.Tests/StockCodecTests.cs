using System.Text.Json;
using Libert.Core.Identity;

namespace Libert.Economy.Tests;

/// <summary>
/// The capture contract of a stock: roundtrip through the stable key,
/// and a reader that re-checks every rule the service enforces.
/// </summary>
public sealed class StockCodecTests
{
    private static readonly ContentId Fruit =
        ContentId.Parse("prehistoire.item.fruit");

    [Fact]
    public void Key_IsTheStableEconomyStockKey()
    {
        Assert.Equal("economy.stock", new StockCodec().Key.Value.ToString());
    }

    [Fact]
    public void RoundTrip_PreservesEveryLine()
    {
        var codec = new StockCodec();
        var stock = new Stock([
            new StockLine(Fruit, 3),
            new StockLine(ContentId.Parse("prehistoire.item.meat"), 1)
        ]);

        var json = codec.Write(stock);
        var back = codec.Read(json);

        Assert.True(back.IsSuccess, back.Error?.Message);
        Assert.Equal(2, back.Value.Lines.Length);
        Assert.Equal(3, back.Value.Lines[0].Quantity);
        Assert.Equal(1, back.Value.Lines[1].Quantity);
    }

    [Fact]
    public void Write_AStockBreakingTheRules_Throws()
    {
        var codec = new StockCodec();

        Assert.Throws<InvalidOperationException>(() => codec.Write(
            new Stock([new StockLine(Fruit, 0)])));
        Assert.Throws<InvalidOperationException>(() => codec.Write(
            new Stock([new StockLine(default, 1)])));
        Assert.Throws<InvalidOperationException>(() => codec.Write(
            new Stock([new StockLine(Fruit, 1), new StockLine(Fruit, 2)])));
    }

    [Fact]
    public void Read_RefusesShapesTheRulesWouldRefuse()
    {
        var codec = new StockCodec();

        Assert.True(codec.Read("[]").IsFailure);
        Assert.True(codec.Read("{}").IsFailure);
        Assert.True(codec.Read(
            "{\"lines\":[{\"resource\":\" \",\"quantity\":1}]}").IsFailure);
        Assert.True(codec.Read(
            "{\"lines\":[{\"resource\":\"" + Fruit
            + "\",\"quantity\":0}]}").IsFailure);
        Assert.True(codec.Read(
            "{\"lines\":[{\"resource\":\"" + Fruit
            + "\",\"quantity\":1},{\"resource\":\"" + Fruit
            + "\",\"quantity\":2}]}").IsFailure);
        Assert.True(codec.Read("{oops").IsFailure);
    }

    [Fact]
    public void Read_AnEmptyLinesArray_IsAnEmptyStock()
    {
        var codec = new StockCodec();
        var back = codec.Read("{\"lines\":[]}");

        Assert.True(back.IsSuccess);
        Assert.Empty(back.Value.Lines);
    }
}
