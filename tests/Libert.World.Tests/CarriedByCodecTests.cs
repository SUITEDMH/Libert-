using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Simulation.Entities;
using Libert.World;
using Xunit;

namespace Libert.World.Tests;

public sealed class CarriedByCodecTests
{
    [Fact]
    public void RoundTrip_PreservesTheCarrier()
    {
        var codec = new CarriedByCodec();
        var carrier = EntityId.New();

        var read = codec.Read(codec.Write(new CarriedBy(carrier)));

        Assert.True(read.IsSuccess, read.Error?.Message);
        Assert.Equal("world.carried_by", codec.Key.Value);
        Assert.Equal(carrier, read.Value.Carrier);
    }

    [Fact]
    public void Read_RefusesMissingMalformedAndEmptyCarriers()
    {
        var codec = new CarriedByCodec();

        Assert.Equal("world.carried_by_invalid", codec.Read("not json").Error?.Code);
        Assert.Equal("world.carried_by_invalid", codec.Read("{}").Error?.Code);
        Assert.Equal("world.carried_by_invalid",
            codec.Read("{\"carrier\":5}").Error?.Code);
        Assert.Equal("world.carried_by_invalid",
            codec.Read("{\"carrier\":\"" + Guid.Empty + "\"}").Error?.Code);
    }

    [Fact]
    public void Write_RefusesAnEmptyCarrier()
    {
        var codec = new CarriedByCodec();

        Assert.Throws<InvalidOperationException>(() => codec.Write(
            new CarriedBy(new EntityId(Guid.Empty))));
    }

    [Fact]
    public void CaptureAndRestore_PreserveCarriedBy()
    {
        var source = new EntityStore();
        var player = source.Create().Value;
        var stone = source.Create().Value;
        Assert.True(source.Set(player,
            new Location(new WorldPosition(10, 10))).IsSuccess);
        Assert.True(source.Set(stone,
            new Location(new WorldPosition(10, 10))).IsSuccess);
        Assert.True(source.Set(stone, new CarriedBy(player)).IsSuccess);

        var system = new EntityStoreSystem(source, Codecs());
        var json = system.CaptureState();
        Assert.NotNull(json);

        var restored = new EntityStore();
        var restore = new EntityStoreSystem(restored, Codecs());
        var restoredResult = restore.RestoreState(json);

        Assert.True(restoredResult.IsSuccess, restoredResult.Error?.Message);
        Assert.Equal(player, restored.Get<CarriedBy>(stone).Value.Carrier);
        Assert.Equal(new WorldPosition(10, 10),
            restored.Get<Location>(stone).Value.Position);
    }

    private static ComponentCodecRegistry Codecs()
    {
        var codecs = new ComponentCodecRegistry();
        Assert.True(codecs.Register(new LocationCodec()).IsSuccess);
        Assert.True(codecs.Register(new CarriedByCodec()).IsSuccess);
        return codecs;
    }
}
