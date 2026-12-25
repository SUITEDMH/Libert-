using System.Text.Json.Nodes;
using Libert.AI;
using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Simulation.Entities;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Time;
using Libert.World;

namespace Libert.Robustness.Tests;

/// <summary>
/// Third robustness wave, save format angle: the entity store is shared by
/// every module, and each module owns the codec of its own components. These
/// tests pin the consequences of that split: a component the registry does
/// not know must stop the save instead of vanishing from it, a save must be a
/// stable function of the store whatever the order things were added in, and
/// a capture read back must be the very same capture.
/// </summary>
public sealed class EntitySaveContractTests
{
    private static readonly EntityId KnownId =
        new(Guid.Parse("11111111-1111-1111-1111-111111111111"));

    private static ComponentCodecRegistry FullCodecs()
    {
        var codecs = new ComponentCodecRegistry();
        Assert.True(codecs.Register(new NeedsCodec()).IsSuccess);
        Assert.True(codecs.Register(new LocationCodec()).IsSuccess);
        Assert.True(codecs.Register(new WalkerCodec()).IsSuccess);
        Assert.True(codecs.Register(new CharacterIdentityCodec()).IsSuccess);
        Assert.True(codecs.Register(new AppearanceCodec()).IsSuccess);
        Assert.True(codecs.Register(new VitalAttributesCodec()).IsSuccess);
        return codecs;
    }

    private static EntityStore StoreWithNeedsAndLocation()
    {
        var store = new EntityStore();
        Assert.True(store.AddEntity(KnownId).IsSuccess);
        Assert.True(store.Add(KnownId, new Needs(80, 70)).IsSuccess);
        Assert.True(store.Add(KnownId, new Location(new WorldPosition(5, 6))).IsSuccess);
        return store;
    }

    private static string Tamper(string json, Action<JsonObject> edit)
    {
        var root = JsonNode.Parse(json) as JsonObject;
        Assert.NotNull(root);
        edit(root!);
        return root!.ToJsonString();
    }

    [Fact]
    public void TheSameKeyUnderTwoCodecs_IsRefused()
    {
        var codecs = new ComponentCodecRegistry();
        Assert.True(codecs.Register(new NeedsCodec()).IsSuccess);

        var duplicate = codecs.Register(new NeedsCodec());

        Assert.True(duplicate.IsFailure);
        Assert.Equal("entity.codec_duplicate_key", duplicate.Error!.Code);
    }

    [Fact]
    public void TheSameComponentTypeUnderAnotherKey_IsRefused()
    {
        // Two modules claiming the same component type would make the save
        // depend on registration order, and the second reader would never
        // see what the first one wrote.
        var codecs = new ComponentCodecRegistry();
        Assert.True(codecs.Register(new NeedsCodec()).IsSuccess);

        var alias = codecs.Register(new NeedsAliasCodec());

        Assert.True(alias.IsFailure);
        Assert.Equal("entity.codec_duplicate_type", alias.Error!.Code);
    }

    [Fact]
    public void ACodecWithoutAKey_IsRefused()
    {
        var codecs = new ComponentCodecRegistry();

        var refused = codecs.Register(new KeylessCodec());

        Assert.True(refused.IsFailure);
        Assert.Equal("entity.codec_invalid_key", refused.Error!.Code);
    }

    [Fact]
    public async Task AComponentNoCodecKnows_RefusesTheSave_InsteadOfDroppingIt()
    {
        // The session composes a store that holds a component whose module
        // was not composed with it. The save must be refused as a whole: a
        // save that silently loses a component is worse than no save.
        var store = StoreWithNeedsAndLocation();
        var codecs = new ComponentCodecRegistry();
        Assert.True(codecs.Register(new NeedsCodec()).IsSuccess);

        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(new EntityStoreSystem(store, codecs)).IsSuccess);

        var writer = new TestWorld.RecordingWriter();
        var session = new SessionCoordinator(
            SessionId.New(),
            scheduler,
            timeSource: new TestWorld.FrozenTimeSource(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
            saveOptions: new SessionSaveOptions(writer, automaticInterval: null));

        var initialized = await session.InitializeAsync();
        Assert.True(initialized.IsSuccess, $"{initialized.Error?.Code}");

        var save = await session.SaveAsync();

        Assert.True(save.IsFailure);
        Assert.Equal("scheduler.capture_state_failed", save.Error!.Code);
        Assert.Null(writer.Last);

        // A refused save must cost nothing: the session goes on.
        Assert.True(session.Update(TimeSpan.FromSeconds(1)).IsSuccess);
    }

    [Fact]
    public void ACaptureIsStableTwice_AndDoesNotDependOnTheOrderOfInsertion()
    {
        // Two stores holding the same facts built in the opposite order must
        // produce the same bytes, and capturing twice must not drift.
        var first = StoreWithNeedsAndLocation();

        var second = new EntityStore();
        Assert.True(second.AddEntity(KnownId).IsSuccess);
        Assert.True(second.Add(KnownId, new Location(new WorldPosition(5, 6))).IsSuccess);
        Assert.True(second.Add(KnownId, new Needs(80, 70)).IsSuccess);

        var firstSystem = new EntityStoreSystem(first, FullCodecs());
        var secondSystem = new EntityStoreSystem(second, FullCodecs());

        var json = firstSystem.CaptureState();
        Assert.NotNull(json);
        Assert.Equal(json, firstSystem.CaptureState());
        Assert.Equal(json, secondSystem.CaptureState());
    }

    [Fact]
    public void ReadBackACapture_IsAFixpoint_AndKeepsEveryComponent()
    {
        // restore(capture(x)) then capture again must give the same bytes:
        // otherwise two successive saves of the same world differ, and the
        // player sees a "changed" state that never changed.
        var source = StoreWithNeedsAndLocation();
        var json = new EntityStoreSystem(source, FullCodecs()).CaptureState();
        Assert.NotNull(json);

        var target = new EntityStore();
        var targetSystem = new EntityStoreSystem(target, FullCodecs());

        var restored = targetSystem.RestoreState(json);
        Assert.True(restored.IsSuccess, $"{restored.Error?.Code}");

        Assert.Equal(json, targetSystem.CaptureState());

        var needs = target.Get<Needs>(KnownId);
        Assert.True(needs.IsSuccess, $"{needs.Error?.Code}");
        Assert.Equal(new Needs(80, 70), needs.Value);

        var location = target.Get<Location>(KnownId);
        Assert.True(location.IsSuccess, $"{location.Error?.Code}");
        Assert.Equal(new WorldPosition(5, 6), location.Value.Position);
    }

    [Fact]
    public void RestoringIntoAStoreThatAlreadyHoldsSomething_IsRefused()
    {
        // A restore applies a whole world: merging it into a populated store
        // would give a world that neither the save nor the session describes.
        var source = StoreWithNeedsAndLocation();
        var json = new EntityStoreSystem(source, FullCodecs()).CaptureState();
        Assert.NotNull(json);

        var targetStore = new EntityStore();
        Assert.True(targetStore.AddEntity(EntityId.New()).IsSuccess);
        var target = new EntityStoreSystem(targetStore, FullCodecs());

        var refused = target.RestoreState(json);

        Assert.True(refused.IsFailure);
        Assert.Equal("entity.restore_invalid_state", refused.Error!.Code);
        Assert.Single(targetStore.All());
    }

    [Fact]
    public void ACapturedKeyThatNoCodecKnows_IsRefused()
    {
        var source = StoreWithNeedsAndLocation();
        var json = new EntityStoreSystem(source, FullCodecs()).CaptureState();
        Assert.NotNull(json);

        var tampered = Tamper(json!, root =>
        {
            var components = FirstComponents(root);
            components[0]!["key"] = "test.unknown";
        });

        var target = new EntityStoreSystem(new EntityStore(), FullCodecs());
        var refused = target.RestoreState(tampered);

        Assert.True(refused.IsFailure);
        Assert.Equal("entity.restore_unknown_component", refused.Error!.Code);
    }

    [Fact]
    public void TheSameComponentTwiceInACapture_IsRefused()
    {
        var source = StoreWithNeedsAndLocation();
        var json = new EntityStoreSystem(source, FullCodecs()).CaptureState();
        Assert.NotNull(json);

        var tampered = Tamper(json!, root =>
        {
            var components = FirstComponents(root);
            components.Add(components[0]!.DeepClone());
        });

        var target = new EntityStoreSystem(new EntityStore(), FullCodecs());
        var refused = target.RestoreState(tampered);

        Assert.True(refused.IsFailure);
        Assert.Equal("entity.restore_duplicate_component", refused.Error!.Code);
    }

    [Fact]
    public void TheSameEntityTwiceInACapture_IsRefused()
    {
        var source = StoreWithNeedsAndLocation();
        var json = new EntityStoreSystem(source, FullCodecs()).CaptureState();
        Assert.NotNull(json);

        var tampered = Tamper(json!, root =>
        {
            var entities = root["entities"]!.AsArray();
            entities.Add(entities[0]!.DeepClone());
        });

        var target = new EntityStoreSystem(new EntityStore(), FullCodecs());
        var refused = target.RestoreState(tampered);

        Assert.True(refused.IsFailure);
        Assert.Equal("entity.restore_duplicate_id", refused.Error!.Code);
    }

    private static JsonArray FirstComponents(JsonObject root)
        => root["entities"]!.AsArray()[0]!["components"]!.AsArray();

    /// <summary>Codec for needs under another key: the alias a second module
    /// would register by mistake.</summary>
    private sealed class NeedsAliasCodec : IComponentCodec<Needs>
    {
        private readonly NeedsCodec _inner = new();

        public ContentId Key { get; } = ContentId.Parse("test.needs-alias");

        public string Write(Needs component) => _inner.Write(component);

        public Result<Needs> Read(string json) => _inner.Read(json);
    }

    /// <summary>Codec that never names a key.</summary>
    private sealed class KeylessCodec : IComponentCodec<VitalAttributes>
    {
        public ContentId Key => default;

        public string Write(VitalAttributes component)
            => throw new InvalidOperationException("jamais écrit");

        public Result<VitalAttributes> Read(string json)
            => throw new InvalidOperationException("jamais lu");
    }
}
