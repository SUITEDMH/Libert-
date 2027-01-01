using Libert.Core.Identity;

namespace Libert.Economy.Tests;

/// <summary>Adversarial coverage for the economy save payloads.</summary>
public sealed class CodecHardeningTests
{
    [Fact]
    public void Stock_ReadRefusesAmbiguousPayloads()
    {
        var codec = new StockCodec();
        var resource = ContentId.Parse("prehistoire.item.fruit");

        AssertFailure(codec.Read(null!));
        AssertFailure(codec.Read("{\"lines\":[],\"extra\":true}"));
        AssertFailure(codec.Read("{\"lines\":[],\"lines\":[]}"));
        AssertFailure(codec.Read(
            $"{{\"lines\":[{{\"resource\":\"{resource}\",\"quantity\":1,\"extra\":true}}]}}"));
        AssertFailure(codec.Read(
            $"{{\"lines\":[{{\"resource\":\"{resource}\",\"quantity\":1,\"quantity\":2}}]}}"));
    }

    [Fact]
    public void ResourceNode_ReadRefusesAmbiguousPayloads()
    {
        var codec = new ResourceNodeCodec();
        var item = ContentId.Parse("prehistoire.item.fruit");

        AssertFailure(codec.Read(null!));
        AssertFailure(codec.Read(
            $"{{\"item\":\"{item}\",\"quantity\":1,\"extra\":true}}"));
        AssertFailure(codec.Read(
            $"{{\"item\":\"{item}\",\"quantity\":1,\"quantity\":2}}"));
    }

    [Fact]
    public void InheritanceSettlement_ReadRefusesAmbiguousPayloads()
    {
        var codec = new InheritanceSettlementCodec();

        AssertFailure(codec.Read(null!));
        AssertFailure(codec.Read("{\"settledAt\":1,\"extra\":true}"));
        AssertFailure(codec.Read("{\"settledAt\":1,\"settledAt\":2}"));
    }

    [Fact]
    public void Write_RefusesAnUninitializedStock()
    {
        Assert.Throws<InvalidOperationException>(() =>
            new StockCodec().Write(new Stock(default)));
    }

    private static void AssertFailure(Libert.Core.Results.Result<Stock> result)
        => Assert.True(result.IsFailure);

    private static void AssertFailure(Libert.Core.Results.Result<ResourceNode> result)
        => Assert.True(result.IsFailure);

    private static void AssertFailure(Libert.Core.Results.Result<InheritanceSettlement> result)
        => Assert.True(result.IsFailure);
}
