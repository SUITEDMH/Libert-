using Libert.Core.Identity;
using Libert.World;

namespace Libert.AI.Tests;

public sealed class WalkerCodecTests
{
    [Fact]
    public void RoundTripsTheWalker()
    {
        var codec = new WalkerCodec();

        var read = codec.Read(codec.Write(
            new Walker(new WorldPosition(-3, 12), 10, 4_000_000)));

        Assert.True(read.IsSuccess);
        Assert.Equal(new Walker(new WorldPosition(-3, 12), 10, 4_000_000),
            read.Value);
        Assert.Equal(ContentId.Parse("ai.walker"), codec.Key);
    }

    [Fact]
    public void Write_RefusesValuesTheRulesWouldRefuse()
    {
        var codec = new WalkerCodec();

        // An invalid value must fail the save now, not poison it for later.
        Assert.Throws<InvalidOperationException>(() => codec.Write(
            new Walker(new WorldPosition(1, 1), 0, 0)));
        Assert.Throws<InvalidOperationException>(() => codec.Write(
            new Walker(new WorldPosition(1, 1),
                Walker.MaxSpeedPerSecond + 1, 0)));
        Assert.Throws<InvalidOperationException>(() => codec.Write(
            new Walker(new WorldPosition(1, 1), 10, -1)));
        Assert.Throws<InvalidOperationException>(() => codec.Write(
            new Walker(new WorldPosition(1, 1), 10, TimeSpan.TicksPerSecond)));
        Assert.NotNull(codec.Write(
            new Walker(new WorldPosition(1, 1), 1, 0)));
        Assert.NotNull(codec.Write(
            new Walker(new WorldPosition(1, 1),
                Walker.MaxSpeedPerSecond, TimeSpan.TicksPerSecond - 1)));
    }

    [Fact]
    public void Read_RechecksEveryField()
    {
        var codec = new WalkerCodec();

        Assert.Equal("ai.walker_invalid",
            codec.Read("{\"targetX\":1,\"targetY\":1,\"speedPerSecond\":0,"
                + "\"carryUnitTicks\":0}").Error?.Code);
        Assert.Equal("ai.walker_invalid",
            codec.Read("{\"targetX\":1,\"targetY\":1,\"speedPerSecond\":-5,"
                + "\"carryUnitTicks\":0}").Error?.Code);
        Assert.Equal("ai.walker_invalid",
            codec.Read("{\"targetX\":1,\"targetY\":1,\"speedPerSecond\":1000001,"
                + "\"carryUnitTicks\":0}").Error?.Code);
        Assert.Equal("ai.walker_invalid",
            codec.Read("{\"targetX\":1,\"targetY\":1,\"speedPerSecond\":10,"
                + "\"carryUnitTicks\":-1}").Error?.Code);
        Assert.Equal("ai.walker_invalid",
            codec.Read("{\"targetX\":1,\"targetY\":1,\"speedPerSecond\":10,"
                + "\"carryUnitTicks\":10000000}").Error?.Code);
        Assert.Equal("ai.walker_invalid",
            codec.Read("{\"targetY\":1,\"speedPerSecond\":10,"
                + "\"carryUnitTicks\":0}").Error?.Code);
        Assert.Equal("ai.walker_invalid",
            codec.Read("{\"targetX\":1,\"speedPerSecond\":10,"
                + "\"carryUnitTicks\":0}").Error?.Code);
        Assert.Equal("ai.walker_invalid",
            codec.Read("{\"targetX\":\"far\",\"targetY\":1,"
                + "\"speedPerSecond\":10,\"carryUnitTicks\":0}").Error?.Code);
        Assert.Equal("ai.walker_invalid",
            codec.Read("{\"targetX\":1,\"targetY\":1,"
                + "\"speedPerSecond\":\"fast\",\"carryUnitTicks\":0}").Error?.Code);
        Assert.Equal("ai.walker_invalid",
            codec.Read("[1,2,3]").Error?.Code);
        Assert.Equal("ai.walker_invalid",
            codec.Read("not json").Error?.Code);
        Assert.Equal("ai.walker_invalid",
            codec.Read("").Error?.Code);
    }
}
