using System.Text.Json;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Simulation.Entities;

namespace Libert.Simulation.Tests.Entities;

/// <summary>
/// The fast path must not turn a formatting difference into a state conflict.
/// </summary>
public sealed class EntityStoreRestoreComparisonTests
{
    private static readonly ContentId Key = ContentId.Parse("test.comparison_probe");

    [Fact]
    public void RestoreSelected_AcceptsEquivalentJsonWithDifferentFormatting()
    {
        var (system, store, alternateCodec) = NewSystem();
        var id = store.Create().Value;
        Assert.True(store.Add(id, new ProbeComponent(7)).IsSuccess);

        var restored = system.RestoreSelected(Capture(id, alternateCodec, 7), [id]);

        Assert.True(restored.IsSuccess, restored.Error?.Message);
        Assert.Equal(7, store.Get<ProbeComponent>(id).Value.Value);
    }

    [Fact]
    public void RestoreSelected_StillRefusesARealComponentDifference()
    {
        var (system, store, alternateCodec) = NewSystem();
        var id = store.Create().Value;
        Assert.True(store.Add(id, new ProbeComponent(7)).IsSuccess);
        var before = system.CaptureState();

        var restored = system.RestoreSelected(Capture(id, alternateCodec, 8), [id]);

        Assert.True(restored.IsFailure);
        Assert.Equal("entity.restore_duplicate_id", restored.Error?.Code);
        Assert.Equal(before, system.CaptureState());
        Assert.Equal(7, store.Get<ProbeComponent>(id).Value.Value);
    }

    private static (EntityStoreSystem System, EntityStore Store,
        IComponentCodecEntry AlternateCodec) NewSystem()
    {
        var store = new EntityStore();
        var codecs = new ComponentCodecRegistry();
        Assert.True(codecs.Register(new ProbeCodec()).IsSuccess);

        var alternateRegistry = new ComponentCodecRegistry();
        Assert.True(alternateRegistry.Register(new SpacedProbeCodec()).IsSuccess);
        Assert.True(alternateRegistry.TryGetByKey(Key, out var alternateCodec));
        return (new EntityStoreSystem(store, codecs), store, alternateCodec);
    }

    private static CapturedEntityStoreState Capture(
        EntityId id, IComponentCodecEntry codec, int value)
        => new(
        [
            new CapturedEntityState(new EntityInfo(id, null, 0),
                [new CapturedComponentState(codec, new ProbeComponent(value))])
        ]);

    private sealed record ProbeComponent(int Value) : IEntityComponent;

    private sealed class ProbeCodec : IComponentCodec<ProbeComponent>
    {
        public ContentId Key { get; } = ContentId.Parse("test.comparison_probe");

        public string Write(ProbeComponent component)
            => $"{{\"value\":{component.Value}}}";

        public Result<ProbeComponent> Read(string json)
            => Result<ProbeComponent>.Success(new ProbeComponent(ReadValue(json)));
    }

    private sealed class SpacedProbeCodec : IComponentCodec<ProbeComponent>
    {
        public ContentId Key { get; } = ContentId.Parse("test.comparison_probe");

        public string Write(ProbeComponent component)
            => $"{{ \"value\" : {component.Value} }}";

        public Result<ProbeComponent> Read(string json)
            => Result<ProbeComponent>.Success(new ProbeComponent(ReadValue(json)));
    }

    private static int ReadValue(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.GetProperty("value").GetInt32();
    }
}
