using Libert.Core.Identity;

namespace Libert.World.Tests;

public sealed class WorldCodecTests
{
    [Fact]
    public void Zone_RoundTripsWithAndWithoutAParent()
    {
        var codec = new ZoneCodec();
        var parent = EntityId.New();

        var root = codec.Read(codec.Write(
            new Zone("Valley", new ZoneBounds(0, 0, 10, 10), null)));
        var nested = codec.Read(codec.Write(
            new Zone("Hamlet", new ZoneBounds(1, 1, 5, 5), parent)));

        Assert.True(root.IsSuccess);
        Assert.Equal(new Zone("Valley", new ZoneBounds(0, 0, 10, 10), null),
            root.Value);
        Assert.True(nested.IsSuccess);
        Assert.Equal(parent, nested.Value.Parent);
    }

    [Fact]
    public void Zone_CollisionFlagRoundTripsAndDefaultsToFalse()
    {
        var codec = new ZoneCodec();

        var blocked = codec.Read(codec.Write(
            new Zone("Eau", new ZoneBounds(1, 2, 3, 4), null,
                BlocksMovement: true)));
        Assert.True(blocked.IsSuccess, blocked.Error?.Message);
        Assert.True(blocked.Value.BlocksMovement);

        // A save written before the flag existed stays walkable.
        var legacy = codec.Read(
            "{\"name\":\"Sentier\",\"minX\":0,\"minY\":0,"
            + "\"maxX\":9,\"maxY\":9,\"parent\":null}");
        Assert.True(legacy.IsSuccess, legacy.Error?.Message);
        Assert.False(legacy.Value.BlocksMovement);

        var wrong = codec.Read(
            "{\"name\":\"Eau\",\"minX\":0,\"minY\":0,\"maxX\":1,"
            + "\"maxY\":1,\"parent\":null,\"blocksMovement\":\"oui\"}");
        Assert.Equal("world.zone_invalid", wrong.Error?.Code);

        var wrongNumber = codec.Read(
            "{\"name\":\"Eau\",\"minX\":0,\"minY\":0,\"maxX\":1,"
            + "\"maxY\":1,\"parent\":null,\"blocksMovement\":1}");
        Assert.Equal("world.zone_invalid", wrongNumber.Error?.Code);
    }

    [Fact]
    public void Zone_ReadRefusesShapesTheRulesWouldRefuse()
    {
        var codec = new ZoneCodec();

        Assert.Equal("world.zone_invalid", codec.Read("not json").Error?.Code);
        Assert.Equal("world.zone_invalid", codec.Read("{}").Error?.Code);
        Assert.Equal("world.zone_invalid",
            codec.Read("{\"name\":\"   \",\"minX\":0,\"minY\":0,\"maxX\":1,\"maxY\":1,\"parent\":null}")
                .Error?.Code);
        Assert.Equal("world.zone_invalid",
            codec.Read("{\"name\":\"Z\",\"minX\":5,\"minY\":0,\"maxX\":1,\"maxY\":1,\"parent\":null}")
                .Error?.Code);
        Assert.Equal("world.zone_invalid",
            codec.Read("{\"name\":\"Z\",\"minX\":\"a\",\"minY\":0,\"maxX\":1,\"maxY\":1,\"parent\":null}")
                .Error?.Code);
        Assert.Equal("world.zone_invalid",
            codec.Read("{\"name\":\"Z\",\"minX\":0,\"minY\":0,\"maxX\":1,\"maxY\":1,\"parent\":\"nope\"}")
                .Error?.Code);
        Assert.Equal("world.zone_invalid",
            codec.Read("{\"name\":\"Z\",\"minX\":0,\"minY\":0,\"maxX\":1,\"maxY\":1,\"parent\":\"" + Guid.Empty + "\"}")
                .Error?.Code);
        Assert.Equal("world.zone_invalid",
            codec.Read("{\"name\":\"Z\",\"minX\":0,\"minY\":0,\"maxX\":1,\"maxY\":1,\"parent\":5}")
                .Error?.Code);
        Assert.Equal("world.zone_invalid",
            codec.Read("{\"name\":\"Z\",\"minX\":0,\"minY\":0,\"maxX\":1,\"maxY\":1}")
                .Error?.Code);
        Assert.Equal("world.zone_invalid",
            codec.Read("{\"name\":\"Z\",\"name\":\"other\",\"minX\":0,\"minY\":0,"
                + "\"maxX\":1,\"maxY\":1,\"parent\":null}").Error?.Code);
    }

    [Fact]
    public void Zone_WriteRefusesValuesTheRulesWouldRefuse()
    {
        var codec = new ZoneCodec();

        Assert.Throws<InvalidOperationException>(
            () => codec.Write(new Zone("  ", new ZoneBounds(0, 0, 1, 1), null)));
        Assert.Throws<InvalidOperationException>(
            () => codec.Write(new Zone("Z", new ZoneBounds(2, 0, 1, 1), null)));
        Assert.Throws<InvalidOperationException>(
            () => codec.Write(new Zone("Z", new ZoneBounds(0, 0, 1, 1),
                new EntityId(Guid.Empty))));
        Assert.NotNull(codec.Write(
            new Zone("Z", new ZoneBounds(0, 0, 1, 1), null)));
    }

    [Fact]
    public void Location_RoundTripsAnyCoordinates()
    {
        var codec = new LocationCodec();

        var read = codec.Read(codec.Write(
            new Location(new WorldPosition(-9_000_000_000_000, 42))));

        Assert.True(read.IsSuccess);
        Assert.Equal(new WorldPosition(-9_000_000_000_000, 42),
            read.Value.Position);
    }

    [Fact]
    public void Location_ReadRefusesShapesTheRulesWouldRefuse()
    {
        var codec = new LocationCodec();

        Assert.Equal("world.location_invalid",
            codec.Read("not json").Error?.Code);
        Assert.Equal("world.location_invalid",
            codec.Read("{}").Error?.Code);
        Assert.Equal("world.location_invalid",
            codec.Read("{\"x\":1}").Error?.Code);
        Assert.Equal("world.location_invalid",
            codec.Read("{\"x\":\"a\",\"y\":1}").Error?.Code);
        Assert.Equal("world.location_invalid",
            codec.Read("[1,2]").Error?.Code);
    }
}

public sealed class ClimateCodecTests
{
    [Fact]
    public void RoundTrip_PreservesSeasonAndWeather()
    {
        var codec = new ClimateCodec();
        Assert.Equal("world.climate", codec.Key.Value.ToString());

        var json = codec.Write(new Climate(Season.Winter, WeatherKind.Storm));
        var back = codec.Read(json);

        Assert.True(back.IsSuccess, back.Error?.Message);
        Assert.Equal(Season.Winter, back.Value.Season);
        Assert.Equal(WeatherKind.Storm, back.Value.Weather);
    }

    [Fact]
    public void Read_RefusesUndefinedValues()
    {
        var codec = new ClimateCodec();

        Assert.True(codec.Read("{\"season\":9,\"weather\":0}").IsFailure);
        Assert.True(codec.Read("{\"season\":0,\"weather\":9}").IsFailure);
        Assert.True(codec.Read("{\"season\":0}").IsFailure);
        Assert.True(codec.Read("[]").IsFailure);
        Assert.True(codec.Read("{oops").IsFailure);
        Assert.Throws<InvalidOperationException>(() => codec.Write(
            new Climate((Season)9, WeatherKind.Clear)));
    }
}
