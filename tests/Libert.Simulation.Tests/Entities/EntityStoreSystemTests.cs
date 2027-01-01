using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Simulation.Entities;

namespace Libert.Simulation.Tests.Entities;

public sealed class EntityStoreSystemTests
{
    private sealed record ProbeComponent(int Value) : IEntityComponent;

    private sealed record OtherComponent(string Tag) : IEntityComponent;

    private sealed record TagComponent(string Tag) : IEntityComponent;

    [Fact]
    public void CaptureState_WithAnEmptyStore_ReturnsNull()
    {
        var (system, _, _) = NewSystem();

        Assert.Null(system.CaptureState());
    }

    [Fact]
    public void CaptureAndRestore_RoundTripsEntitiesComponentsAndOrder()
    {
        var (source, store, _) = NewSystem();
        var first = store.Create(ContentId.Parse("test.widget"), 3).Value;
        var second = store.Create().Value;
        Assert.True(store.Add(first, new ProbeComponent(7)).IsSuccess);
        Assert.True(store.Add(second, new ProbeComponent(9)).IsSuccess);

        var state = source.CaptureState();

        Assert.NotNull(state);
        Assert.Contains("test.probe", state);
        var (target, targetStore, _) = NewSystem();
        Assert.True(target.RestoreState(state).IsSuccess);

        Assert.Equal([first, second], targetStore.All().ToArray());
        Assert.Equal(store.GetEntity(first).Value,
            targetStore.GetEntity(first).Value);
        Assert.Equal(store.GetEntity(second).Value,
            targetStore.GetEntity(second).Value);
        Assert.Equal(7, targetStore.Get<ProbeComponent>(first).Value.Value);
        Assert.Equal(9, targetStore.Get<ProbeComponent>(second).Value.Value);
    }

    [Fact]
    public void CaptureState_WithAnUnregisteredComponent_Throws()
    {
        var (system, store, _) = NewSystem();
        var id = store.Create().Value;
        Assert.True(store.Add(id, new OtherComponent("tag")).IsSuccess);

        var exception = Assert.Throws<InvalidOperationException>(
            () => system.CaptureState());

        Assert.Contains("OtherComponent", exception.Message);
    }

    [Fact]
    public void CaptureState_SortsComponentKeys()
    {
        var (system, store, _) = NewSystem();
        var id = store.Create().Value;
        // Inserted in the opposite order of the keys: the capture must sort.
        Assert.True(store.Add(id, new TagComponent("t")).IsSuccess);
        Assert.True(store.Add(id, new ProbeComponent(1)).IsSuccess);

        var state = system.CaptureState();

        Assert.NotNull(state);
        Assert.True(
            state!.IndexOf("test.probe", StringComparison.Ordinal)
            < state.IndexOf("test.tag", StringComparison.Ordinal),
            "Component keys must be written in a stable sorted order.");
    }

    [Fact]
    public void CaptureState_IsDeterministicForTheSameState()
    {
        var (source, store, _) = NewSystem();
        var first = store.Create().Value;
        var second = store.Create().Value;
        Assert.True(store.Add(first, new ProbeComponent(7)).IsSuccess);
        Assert.True(store.Add(first, new TagComponent("a")).IsSuccess);
        Assert.True(store.Add(second, new ProbeComponent(9)).IsSuccess);

        var original = source.CaptureState();
        var again = source.CaptureState();
        var (target, targetStore, _) = NewSystem();
        Assert.True(target.RestoreState(original).IsSuccess);
        var recaptured = target.CaptureState();

        Assert.NotNull(original);
        Assert.Equal(original, again);
        Assert.Equal(original, recaptured);
        Assert.Equal(store.All().ToArray(), targetStore.All().ToArray());
    }

    [Fact]
    public void RawCapture_KeepsTheStateAtCaptureTimeWhenTheStoreMovesOn()
    {
        var (system, store, _) = NewSystem();
        var first = store.Create().Value;
        Assert.True(store.Add(first, new ProbeComponent(7)).IsSuccess);

        var raw = system.CaptureRawState();
        var atCapture = system.CaptureState();

        // The store moves on after the raw copy was taken, as it would while a
        // save is being encoded off the session lock (SES-022).
        var second = store.Create().Value;
        Assert.True(store.Add(second, new ProbeComponent(9)).IsSuccess);
        Assert.True(store.Set(first, new ProbeComponent(1)).IsSuccess);

        Assert.NotNull(raw);
        Assert.NotNull(atCapture);
        Assert.Equal(atCapture, system.EncodeState(raw!));

        var (target, targetStore, _) = NewSystem();
        Assert.True(target.RestoreState(system.EncodeState(raw!)).IsSuccess);
        Assert.Equal([first], targetStore.All().ToArray());
        Assert.Equal(7, targetStore.Get<ProbeComponent>(first).Value.Value);
    }

    [Fact]
    public void CaptureDecodedState_CanRestoreTheSameEntitiesWithoutJson()
    {
        var (source, store, _) = NewSystem();
        var id = store.Create().Value;
        Assert.True(store.Add(id, new ProbeComponent(7)).IsSuccess);

        var captured = source.CaptureDecodedState();

        Assert.True(captured.IsSuccess, captured.Error?.Message);
        var (target, targetStore, _) = NewSystem();
        var restored = target.RestoreSelected(
            captured.Value, [id]);
        Assert.True(restored.IsSuccess, restored.Error?.Message);
        Assert.Equal(7, targetStore.Get<ProbeComponent>(id).Value.Value);
    }

    [Fact]
    public void CaptureDecodedState_IsDetachedFromLaterStoreWrites()
    {
        var (source, store, _) = NewSystem();
        var id = store.Create().Value;
        Assert.True(store.Add(id, new ProbeComponent(7)).IsSuccess);
        var captured = source.CaptureDecodedState();
        Assert.True(captured.IsSuccess, captured.Error?.Message);
        Assert.True(store.Set(id, new ProbeComponent(8)).IsSuccess);

        var (target, targetStore, _) = NewSystem();
        var restored = target.RestoreSelected(captured.Value, [id]);

        Assert.True(restored.IsSuccess, restored.Error?.Message);
        Assert.Equal(7, targetStore.Get<ProbeComponent>(id).Value.Value);
    }

    [Fact]
    public void EncodeSelectedState_FiltersEntitiesAndRefusesMissingSelection()
    {
        var (source, store, _) = NewSystem();
        var first = store.Create().Value;
        var second = store.Create().Value;
        Assert.True(store.Add(first, new ProbeComponent(7)).IsSuccess);
        Assert.True(store.Add(second, new ProbeComponent(9)).IsSuccess);
        var captured = source.CaptureDecodedState();
        Assert.True(captured.IsSuccess, captured.Error?.Message);

        var encoded = source.EncodeSelectedState(captured.Value, [first]);
        Assert.True(encoded.IsSuccess, encoded.Error?.Message);
        var read = source.ReadCapturedState(encoded.Value);
        Assert.True(read.IsSuccess, read.Error?.Message);
        Assert.Equal(new[] { first }, read.Value.Entities.Select(entity => entity.Info.Id).ToArray());

        var empty = source.EncodeSelectedState(captured.Value, Array.Empty<EntityId>());
        Assert.True(empty.IsSuccess, empty.Error?.Message);
        Assert.Equal("{\"entities\":[]}", empty.Value);

        var missing = source.EncodeSelectedState(captured.Value, [EntityId.New()]);
        Assert.True(missing.IsFailure);
        Assert.Equal("entity.capture_missing_entity", missing.Error?.Code);
    }

    [Fact]
    public void CaptureDecodedState_WithAnUnregisteredComponent_IsRefused()
    {
        var (source, store, _) = NewSystem();
        var id = store.Create().Value;
        Assert.True(store.Add(id, new OtherComponent("tag")).IsSuccess);

        var captured = source.CaptureDecodedState();

        Assert.True(captured.IsFailure);
        Assert.Equal("entity.capture_unknown_component", captured.Error?.Code);
    }

    [Fact]
    public void RestoreState_WithNullOnAnEmptyStore_Succeeds()
    {
        var (system, _, _) = NewSystem();

        Assert.True(system.RestoreState(null).IsSuccess);
    }

    [Fact]
    public void RestoreState_RefusesAStoreThatIsNotEmpty()
    {
        var (system, store, _) = NewSystem();
        Assert.True(store.Create().IsSuccess);

        var withState = system.RestoreState(null);

        Assert.True(withState.IsFailure);
        Assert.Equal("entity.restore_invalid_state", withState.Error?.Code);
    }

    [Fact]
    public void RestoreState_WithMalformedJson_IsRefused()
    {
        var (system, _, _) = NewSystem();

        var result = system.RestoreState("not json at all");

        Assert.True(result.IsFailure);
        Assert.Equal("entity.restore_invalid_state", result.Error?.Code);
    }

    [Fact]
    public void RestoreState_WithoutAnEntitiesArray_IsRefused()
    {
        var (system, _, _) = NewSystem();

        var result = system.RestoreState("{}");

        Assert.True(result.IsFailure);
        Assert.Equal("entity.restore_invalid_state", result.Error?.Code);
    }

    [Fact]
    public void RestoreState_WithAnUnknownComponentKey_IsRefused()
    {
        var (system, _, _) = NewSystem();
        var state = StateOf(Entity(Guid.NewGuid(), null, 0,
            new JsonObject
            {
                ["key"] = "test.missing",
                ["value"] = new JsonObject()
            }));

        var result = system.RestoreState(state);

        Assert.True(result.IsFailure);
        Assert.Equal("entity.restore_unknown_component", result.Error?.Code);
    }

    [Fact]
    public void RestoreState_WithADuplicateEntity_IsRefused()
    {
        var (system, _, _) = NewSystem();
        var id = Guid.NewGuid();
        var state = StateOf(Entity(id, null, 0), Entity(id, null, 0));

        var result = system.RestoreState(state);

        Assert.True(result.IsFailure);
        Assert.Equal("entity.restore_duplicate_id", result.Error?.Code);
    }

    [Fact]
    public void RestoreState_WithADuplicateComponentKey_IsRefused()
    {
        var (system, _, _) = NewSystem();
        var state = StateOf(Entity(Guid.NewGuid(), null, 0,
            Probe(1, "test.probe"), Probe(2, "test.probe")));

        var result = system.RestoreState(state);

        Assert.True(result.IsFailure);
        Assert.Equal("entity.restore_duplicate_component", result.Error?.Code);
    }

    [Fact]
    public void RestoreState_WithAnInconsistentDefinitionVersion_IsRefused()
    {
        var (system, _, _) = NewSystem();
        var state = StateOf(Entity(Guid.NewGuid(), null, 1));

        var result = system.RestoreState(state);

        Assert.True(result.IsFailure);
        Assert.Equal("entity.restore_invalid_state", result.Error?.Code);
    }

    [Theory]
    [InlineData(-4294967296L)]
    [InlineData(long.MinValue)]
    public void RestoreState_WithDefinitionVersionBelowInt32Range_IsRefusedWithoutWriting(
        long definitionVersion)
    {
        var (system, store, _) = NewSystem();
        var state = StateOf(Entity(Guid.NewGuid(), null, definitionVersion));

        var result = system.RestoreState(state);

        Assert.True(result.IsFailure);
        Assert.Equal("entity.restore_invalid_state", result.Error?.Code);
        Assert.Empty(store.All());
    }

    [Theory]
    [InlineData("root")]
    [InlineData("entity")]
    [InlineData("component")]
    public void RestoreState_WithAnUnknownEnvelopeField_IsRefusedWithoutWriting(string location)
    {
        var (system, store, _) = NewSystem();
        var component = Probe(1, "test.probe");
        var entity = Entity(Guid.NewGuid(), null, 0, component);
        var root = new JsonObject { ["entities"] = new JsonArray(entity) };

        switch (location)
        {
            case "root":
                root["future"] = true;
                break;
            case "entity":
                entity["future"] = true;
                break;
            case "component":
                component["future"] = true;
                break;
        }

        var result = system.RestoreState(root.ToJsonString());

        Assert.True(result.IsFailure);
        Assert.Equal("entity.restore_invalid_state", result.Error?.Code);
        Assert.Empty(store.All());
    }

    [Theory]
    [InlineData("{\"entities\":[],\"entities\":[]}")]
    [InlineData("{\"entities\":[{\"id\":\"11111111-1111-1111-1111-111111111111\",\"id\":\"11111111-1111-1111-1111-111111111111\",\"definitionId\":null,\"definitionVersion\":0,\"components\":[]}]}")]
    [InlineData("{\"entities\":[{\"id\":\"11111111-1111-1111-1111-111111111111\",\"definitionId\":null,\"definitionVersion\":0,\"components\":[{\"key\":\"test.probe\",\"key\":\"test.probe\",\"value\":{\"value\":1}}]}]}")]
    public void RestoreState_WithDuplicateJsonProperties_IsRefusedWithoutWriting(string state)
    {
        var (system, store, _) = NewSystem();

        var result = system.RestoreState(state);

        Assert.True(result.IsFailure);
        Assert.Equal("entity.restore_invalid_state", result.Error?.Code);
        Assert.Empty(store.All());
    }

    private static string StateOf(params JsonNode[] entities)
        => new JsonObject { ["entities"] = new JsonArray(entities) }.ToJsonString();

    private static JsonObject Entity(
        Guid id, string? definitionId, long definitionVersion,
        params JsonNode[] components)
        => new()
        {
            ["id"] = id.ToString("D"),
            ["definitionId"] = definitionId,
            ["definitionVersion"] = definitionVersion,
            ["components"] = new JsonArray(components)
        };

    private static JsonObject Probe(int value, string key)
        => new()
        {
            ["key"] = key,
            ["value"] = new JsonObject { ["value"] = value }
        };

    [Fact]
    public void RestoreState_LeavesTheStoreUntouchedWhenItRefuses()
    {
        var (system, store, _) = NewSystem();
        var kept = store.Create().Value;
        Assert.True(store.Add(kept, new ProbeComponent(1)).IsSuccess);

        var result = system.RestoreState("{}");

        Assert.True(result.IsFailure);
        Assert.Equal([kept], store.All().ToArray());
    }

    [Fact]
    public void RestoreSelected_ReusesIdenticalEntitiesAndKeepsUnrelatedEntities()
    {
        var (source, sourceStore, _) = NewSystem();
        var first = sourceStore.Create().Value;
        var second = sourceStore.Create().Value;
        Assert.True(sourceStore.Add(first, new ProbeComponent(7)).IsSuccess);
        Assert.True(sourceStore.Add(second, new ProbeComponent(9)).IsSuccess);
        var state = source.ReadCapturedState(source.CaptureState()).Value;

        var (target, targetStore, _) = NewSystem();
        var kept = targetStore.Create().Value;
        Assert.True(targetStore.Add(kept, new TagComponent("keep")).IsSuccess);

        var restored = target.RestoreSelected(state, [first, second]);

        Assert.True(restored.IsSuccess, restored.Error?.Message);
        Assert.Equal(3, targetStore.Count);
        Assert.Equal(7, targetStore.Get<ProbeComponent>(first).Value.Value);
        Assert.Equal(9, targetStore.Get<ProbeComponent>(second).Value.Value);
        Assert.Equal("keep", targetStore.Get<TagComponent>(kept).Value.Tag);
        Assert.True(target.RestoreSelected(state, [first]).IsSuccess);

        Assert.True(targetStore.Set(first, new ProbeComponent(8)).IsSuccess);
        var before = target.CaptureState();
        var conflict = target.RestoreSelected(state, [first]);
        Assert.True(conflict.IsFailure);
        Assert.Equal("entity.restore_duplicate_id", conflict.Error?.Code);
        Assert.Equal(before, target.CaptureState());
    }

    [Fact]
    public void RestoreSelected_RollsBackCreatedEntitiesWhenAComponentCannotBeAttached()
    {
        var (target, targetStore, codecs) = NewSystem();
        var kept = targetStore.Create().Value;
        Assert.True(targetStore.Add(kept, new TagComponent("keep")).IsSuccess);
        var before = target.CaptureState();
        Assert.True(codecs.TryGetByKey(ContentId.Parse("test.probe"), out var codec));
        var first = EntityId.New();
        var second = EntityId.New();
        var state = new CapturedEntityStoreState(
        [
            new CapturedEntityState(new EntityInfo(first, null, 0),
                [new CapturedComponentState(codec, new ProbeComponent(1))]),
            new CapturedEntityState(new EntityInfo(second, null, 0),
                [new CapturedComponentState(codec, new object())])
        ]);

        var restored = target.RestoreSelected(state, [first, second]);

        Assert.True(restored.IsFailure);
        Assert.Equal("entity.invalid_state", restored.Error?.Code);
        Assert.Equal(before, target.CaptureState());
        Assert.Equal([kept], targetStore.All().ToArray());
    }

    private static (EntityStoreSystem System, EntityStore Store,
        ComponentCodecRegistry Codecs) NewSystem()
    {
        var store = new EntityStore();
        var codecs = new ComponentCodecRegistry();
        Assert.True(codecs.Register(new ProbeCodec()).IsSuccess);
        Assert.True(codecs.Register(new TagCodec()).IsSuccess);
        return (new EntityStoreSystem(store, codecs), store, codecs);
    }

    private sealed class TagCodec : IComponentCodec<TagComponent>
    {
        public ContentId Key { get; } = ContentId.Parse("test.tag");

        public string Write(TagComponent component)
            => new JsonObject { ["tag"] = component.Tag }.ToJsonString();

        public Result<TagComponent> Read(string json)
        {
            try
            {
                if (JsonNode.Parse(json) is not JsonObject obj
                    || obj["tag"] is not JsonValue value
                    || !value.TryGetValue<string>(out var tag))
                    return Result<TagComponent>.Failure(new Error(
                        "test.tag_invalid", "A tag is required.",
                        ErrorSeverity.Error));
                return Result<TagComponent>.Success(new TagComponent(tag));
            }
            catch (JsonException exception)
            {
                return Result<TagComponent>.Failure(new Error(
                    "test.tag_invalid", exception.Message, ErrorSeverity.Error));
            }
        }
    }

    private sealed class ProbeCodec : IComponentCodec<ProbeComponent>
    {
        public ContentId Key { get; } = ContentId.Parse("test.probe");

        public string Write(ProbeComponent component)
            => new JsonObject { ["value"] = component.Value }.ToJsonString();

        public Result<ProbeComponent> Read(string json)
        {
            try
            {
                if (JsonNode.Parse(json) is not JsonObject obj
                    || obj["value"] is not JsonValue value
                    || !value.TryGetValue<int>(out var parsed))
                    return Result<ProbeComponent>.Failure(new Error(
                        "test.probe_invalid", "A probe value is required.",
                        ErrorSeverity.Error));
                return Result<ProbeComponent>.Success(new ProbeComponent(parsed));
            }
            catch (JsonException exception)
            {
                return Result<ProbeComponent>.Failure(new Error(
                    "test.probe_invalid", exception.Message, ErrorSeverity.Error));
            }
        }
    }
}
