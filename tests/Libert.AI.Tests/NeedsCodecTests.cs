using Libert.Core.Identity;

namespace Libert.AI.Tests;

public sealed class NeedsCodecTests
{
    [Fact]
    public void RoundTripsTheNeeds()
    {
        var codec = new NeedsCodec();

        var read = codec.Read(codec.Write(new Needs(40, 60)));

        Assert.True(read.IsSuccess);
        Assert.Equal(new Needs(40, 60), read.Value);
        Assert.Equal(ContentId.Parse("ai.needs"), codec.Key);
    }

    [Fact]
    public void Write_RefusesValuesTheRulesWouldRefuse()
    {
        var codec = new NeedsCodec();

        // An invalid value must fail the save now, not poison it for later.
        Assert.Throws<InvalidOperationException>(
            () => codec.Write(new Needs(101, 50)));
        Assert.Throws<InvalidOperationException>(
            () => codec.Write(new Needs(50, -1)));
        Assert.NotNull(codec.Write(new Needs(0, 100)));
    }

    [Fact]
    public void Read_RechecksBothRanges()
    {
        var codec = new NeedsCodec();

        Assert.Equal("ai.needs_invalid",
            codec.Read("{\"hunger\":-1,\"energy\":50}").Error?.Code);
        Assert.Equal("ai.needs_invalid",
            codec.Read("{\"hunger\":101,\"energy\":50}").Error?.Code);
        Assert.Equal("ai.needs_invalid",
            codec.Read("{\"hunger\":50,\"energy\":-1}").Error?.Code);
        Assert.Equal("ai.needs_invalid",
            codec.Read("{\"hunger\":50,\"energy\":101}").Error?.Code);
        Assert.Equal("ai.needs_invalid",
            codec.Read("{\"hunger\":50}").Error?.Code);
        Assert.Equal("ai.needs_invalid",
            codec.Read("{\"hunger\":\"full\",\"energy\":50}").Error?.Code);
        Assert.Equal("ai.needs_invalid",
            codec.Read("not json").Error?.Code);
        Assert.Equal("ai.needs_invalid",
            codec.Read("[1,2]").Error?.Code);
        Assert.True(codec.Read("{\"hunger\":0,\"energy\":100}").IsSuccess);
        Assert.True(codec.Read("{\"hunger\":100,\"energy\":0}").IsSuccess);
    }
}
