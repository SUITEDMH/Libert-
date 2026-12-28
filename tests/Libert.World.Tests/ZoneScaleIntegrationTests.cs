using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Simulation.Entities;

namespace Libert.World.Tests;

public sealed class ZoneScaleIntegrationTests
{
    [Fact]
    public void Create_DefaultsToIdentityAndAcceptsExplicitScale()
    {
        var store = new EntityStore();
        var scale = Scale(2);

        var plain = Zones.Create(store, "Plain",
            new ZoneBounds(0, 0, 100, 100)).Value;
        var detailed = Zones.Create(store, "Detailed",
            new ZoneBounds(10, 10, 20, 20), parent: plain, scale: scale).Value;

        Assert.Equal(ZoneScale.Identity, store.Get<Zone>(plain).Value.Scale);
        Assert.Equal(scale, store.Get<Zone>(detailed).Value.Scale);
        Assert.Equal(new ZoneBounds(10, 10, 20, 20),
            store.Get<Zone>(detailed).Value.Bounds);
    }

    [Fact]
    public void Codec_RoundTripsScaleAndWritesWorldUnitsPerCell()
    {
        var codec = new ZoneCodec();
        var zone = new Zone("Detailed", new ZoneBounds(0, 0, 10, 10), null)
        {
            Scale = Scale(0.5m)
        };

        var json = codec.Write(zone);
        var obj = JsonNode.Parse(json)!.AsObject();
        Assert.Equal(0.5m, obj["worldUnitsPerCell"]!.GetValue<decimal>());

        var read = codec.Read(json);
        Assert.True(read.IsSuccess, read.Error?.Message);
        Assert.Equal(zone, read.Value);
        Assert.Equal(zone.Scale, read.Value.Scale);
    }

    [Fact]
    public void Codec_LegacyWithoutScale_ReadsIdentityAndNextWriteIncludesIt()
    {
        var codec = new ZoneCodec();
        var legacy = codec.Read(
            "{\"name\":\"Legacy\",\"minX\":0,\"minY\":0,"
            + "\"maxX\":9,\"maxY\":9,\"parent\":null}");
        Assert.True(legacy.IsSuccess, legacy.Error?.Message);
        Assert.Equal(ZoneScale.Identity, legacy.Value.Scale);

        var written = codec.Write(legacy.Value);
        var obj = JsonNode.Parse(written)!.AsObject();
        Assert.Equal(1m, obj["worldUnitsPerCell"]!.GetValue<decimal>());

        var roundTrip = codec.Read(written);
        Assert.True(roundTrip.IsSuccess, roundTrip.Error?.Message);
        Assert.Equal(legacy.Value, roundTrip.Value);
    }

    [Fact]
    public void Codec_RefusesInvalidScaleValues()
    {
        var codec = new ZoneCodec();
        var invalidValues = new[]
        {
            "0", "-1", "\"2\"", "null", "true", "[]", "{}", "1e1000"
        };

        foreach (var value in invalidValues)
        {
            var json = "{\"name\":\"Z\",\"minX\":0,\"minY\":0,"
                + "\"maxX\":1,\"maxY\":1,\"parent\":null,"
                + "\"worldUnitsPerCell\":" + value + "}";
            var result = codec.Read(json);

            Assert.True(result.IsFailure, value);
            Assert.Equal("world.zone_invalid", result.Error?.Code);
        }
    }

    [Fact]
    public void StoreRestore_LegacyZoneGetsIdentityAndNextCaptureWritesScale()
    {
        var codecs = new ComponentCodecRegistry();
        Assert.True(codecs.Register(new ZoneCodec()).IsSuccess);
        var originalStore = new EntityStore();
        var zoneId = Zones.Create(originalStore, "Legacy",
            new ZoneBounds(0, 0, 9, 9)).Value;
        var originalSystem = new EntityStoreSystem(originalStore, codecs);
        var current = originalSystem.CaptureState();
        Assert.NotNull(current);

        // Remove only the new optional field from the real store payload.
        var root = JsonNode.Parse(current!)!.AsObject();
        var zone = root["entities"]![0]!["components"]![0]!["value"]!.AsObject();
        Assert.True(zone.Remove("worldUnitsPerCell"));

        var restoredStore = new EntityStore();
        var restoredSystem = new EntityStoreSystem(restoredStore, codecs);
        var restored = restoredSystem.RestoreState(root.ToJsonString());
        Assert.True(restored.IsSuccess, restored.Error?.Message);
        Assert.Equal(ZoneScale.Identity, restoredStore.Get<Zone>(zoneId).Value.Scale);

        var nextRoot = JsonNode.Parse(restoredSystem.CaptureState()!)!.AsObject();
        var nextZone = nextRoot["entities"]![0]!["components"]![0]!["value"]!.AsObject();
        Assert.Equal(1m, nextZone["worldUnitsPerCell"]!.GetValue<decimal>());
    }

    [Fact]
    public void Codec_WriteRefusesMissingScale()
    {
        var codec = new ZoneCodec();
        var zone = new Zone("Z", new ZoneBounds(0, 0, 1, 1), null)
        {
            Scale = null!
        };

        Assert.Throws<InvalidOperationException>(() => codec.Write(zone));
    }

    private static ZoneScale Scale(decimal value)
    {
        var result = ZoneScale.Create(value);
        Assert.True(result.IsSuccess, result.Error?.Message);
        return result.Value;
    }
}
