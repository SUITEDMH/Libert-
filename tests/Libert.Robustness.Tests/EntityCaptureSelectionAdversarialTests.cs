using System.Text.Json.Nodes;
using Libert.AI;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Simulation.Entities;
using Libert.World;
using Xunit;

namespace Libert.Robustness.Tests;

/// <summary>
/// Attacks the selected-capture boundary with decoded states that could not be
/// produced by a valid store. A refusal must be a Result, never an unreadable
/// fragment or an exception escaping the capture API.
/// </summary>
public sealed class EntityCaptureSelectionAdversarialTests
{
    private static readonly EntityId Id =
        new(Guid.Parse("11111111-1111-1111-1111-111111111111"));

    [Fact]
    public void ADuplicateComponent_IsRefusedInsteadOfWritingAnUnreadableFragment()
    {
        var codecs = Codecs();
        var capture = Capture(
            new EntityInfo(Id, null, 0),
            NeedsComponent(codecs), NeedsComponent(codecs));
        var system = new EntityStoreSystem(new EntityStore(), codecs);

        var encoded = system.EncodeSelectedState(capture, [Id]);

        Assert.True(encoded.IsFailure);
        Assert.Equal("entity.capture_duplicate_component", encoded.Error?.Code);
    }

    [Fact]
    public void ADefinitionVersionWithoutDefinition_IsRefusedBeforeEncoding()
    {
        var codecs = Codecs();
        var capture = Capture(
            new EntityInfo(Id, null, 1), NeedsComponent(codecs));
        var system = new EntityStoreSystem(new EntityStore(), codecs);

        var encoded = system.EncodeSelectedState(capture, [Id]);

        Assert.True(encoded.IsFailure);
        Assert.Equal("entity.capture_invalid_state", encoded.Error?.Code);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AComponentWithAnInvalidValue_IsRefusedBeforeEncoding(bool nullValue)
    {
        var codecs = Codecs();
        Assert.True(codecs.TryGetByKey(ContentId.Parse("ai.needs"), out var codec));
        object? value = nullValue ? null : new Location(new WorldPosition(5, 6));
        var capture = Capture(
            new EntityInfo(Id, null, 0),
            new CapturedComponentState(codec, value!));
        var system = new EntityStoreSystem(new EntityStore(), codecs);

        var encoded = system.EncodeSelectedState(capture, [Id]);

        Assert.True(encoded.IsFailure);
        Assert.Equal("entity.capture_invalid_state", encoded.Error?.Code);
    }

    [Fact]
    public void ACodecFailure_IsReturnedAsAResultInsteadOfEscaping()
    {
        var codecs = new ComponentCodecRegistry();
        Assert.True(codecs.Register(new ThrowingNeedsCodec()).IsSuccess);
        var capture = Capture(
            new EntityInfo(Id, null, 0), NeedsComponent(codecs));
        var system = new EntityStoreSystem(new EntityStore(), codecs);

        var encoded = system.EncodeSelectedState(capture, [Id]);

        Assert.True(encoded.IsFailure);
        Assert.Equal("entity.capture_state_failed", encoded.Error?.Code);

        var readCodecs = new ComponentCodecRegistry();
        Assert.True(readCodecs.Register(new ThrowingReadNeedsCodec()).IsSuccess);
        var readSystem = new EntityStoreSystem(new EntityStore(), readCodecs);
        var state = State(Entity(Id, Component("ai.needs", new JsonObject())));

        var read = readSystem.ReadCapturedState(state);

        Assert.True(read.IsFailure);
        Assert.Equal("entity.restore_invalid_state", read.Error?.Code);
        Assert.Contains("Adversarial read failure.", read.Error?.Details);

        var targetStore = new EntityStore();
        var target = new EntityStoreSystem(targetStore, readCodecs);
        var restored = target.RestoreState(state);

        Assert.True(restored.IsFailure);
        Assert.Equal("entity.restore_invalid_state", restored.Error?.Code);
        Assert.Empty(targetStore.All());

        var existingStore = new EntityStore();
        Assert.True(existingStore.AddEntity(Id).IsSuccess);
        Assert.True(existingStore.Add(Id, new Needs(50, 70)).IsSuccess);
        var existingSystem = new EntityStoreSystem(existingStore, codecs);
        var existing = existingSystem.RestoreSelected(capture, [Id]);

        Assert.True(existing.IsFailure);
        Assert.Equal("entity.restore_invalid_state", existing.Error?.Code);
        Assert.Contains("Adversarial codec failure.", existing.Error?.Details);
        Assert.Equal(1, existingStore.Count);
        Assert.Equal(new Needs(50, 70), existingStore.Get<Needs>(Id).Value);
    }

    [Fact]
    public void AMalformedDecodedCapture_IsReturnedAsAResultInsteadOfEscaping()
    {
        var codecs = Codecs();
        var store = new EntityStore();
        var system = new EntityStoreSystem(store, codecs);
        var malformed = new[]
        {
            new CapturedEntityStoreState(null!),
            new CapturedEntityStoreState([null!]),
            new CapturedEntityStoreState([
                new CapturedEntityState(new EntityInfo(Id, null, 0), null!)]),
            new CapturedEntityStoreState([
                new CapturedEntityState(new EntityInfo(Id, null, 0), [null!])]),
            new CapturedEntityStoreState([
                new CapturedEntityState(new EntityInfo(Id, null, 0),
                    [new CapturedComponentState(null!, new Needs(50, 70))])])
        };

        foreach (var capture in malformed)
        {
            var restored = system.RestoreSelected(capture, [Id]);

            Assert.True(restored.IsFailure);
            Assert.Equal("entity.restore_invalid_state", restored.Error?.Code);
            Assert.Empty(store.All());
        }
    }

    [Fact]
    public void ACodecMetadataFailure_IsReturnedAsAResultInsteadOfEscaping()
    {
        var store = new EntityStore();
        var system = new EntityStoreSystem(store, Codecs());
        var capture = Capture(
            new EntityInfo(Id, null, 0),
            new CapturedComponentState(new ThrowingMetadataCodec(), new Needs(50, 70)));

        var restored = system.RestoreSelected(capture, [Id]);

        Assert.True(restored.IsFailure);
        Assert.Equal("entity.restore_invalid_state", restored.Error?.Code);
        Assert.Empty(store.All());
    }

    [Fact]
    public void ASelectiveRead_SkipsCodecsOutsideTheSelection()
    {
        var codecs = new ComponentCodecRegistry();
        Assert.True(codecs.Register(new ThrowingNeedsCodec()).IsSuccess);
        var system = new EntityStoreSystem(new EntityStore(), codecs);
        var other = new EntityId(Guid.Parse("22222222-2222-2222-2222-222222222222"));
        var state = State(
            Entity(Id),
            Entity(other, Component("ai.needs", new JsonObject())));

        var selected = system.ReadCapturedState(state, [Id]);

        Assert.True(selected.IsSuccess, selected.Error?.Message);
        Assert.Equal([Id], selected.Value.Entities.Select(entity => entity.Info.Id).ToArray());

        var selectedFailure = system.ReadCapturedState(state, [other]);
        Assert.True(selectedFailure.IsFailure);
        Assert.Equal("test.throwing_codec", selectedFailure.Error?.Code);

        var complete = system.ReadCapturedState(state);
        Assert.True(complete.IsFailure);
        Assert.Equal("test.throwing_codec", complete.Error?.Code);
    }

    [Fact]
    public void ASelectiveRead_StillRefusesUnknownKeysOutsideTheSelection()
    {
        var system = new EntityStoreSystem(new EntityStore(), Codecs());
        var other = new EntityId(Guid.Parse("22222222-2222-2222-2222-222222222222"));
        var state = State(
            Entity(Id),
            Entity(other, Component("test.missing", new JsonObject())));

        var selected = system.ReadCapturedState(state, [Id]);
        Assert.True(selected.IsFailure);
        Assert.Equal("entity.restore_unknown_component", selected.Error?.Code);

        var selectedUnknown = system.ReadCapturedState(state, [other]);
        Assert.True(selectedUnknown.IsFailure);
        Assert.Equal("entity.restore_unknown_component", selectedUnknown.Error?.Code);
    }

    [Fact]
    public void ASelectiveRead_SkipsInvalidValuesOutsideTheSelection()
    {
        var system = new EntityStoreSystem(new EntityStore(), Codecs());
        var other = new EntityId(Guid.Parse("22222222-2222-2222-2222-222222222222"));
        var state = State(
            Entity(Id),
            Entity(other, Component("ai.needs", new JsonObject())));

        var selected = system.ReadCapturedState(state, [Id]);
        Assert.True(selected.IsSuccess, selected.Error?.Message);

        var selectedInvalid = system.ReadCapturedState(state, [other]);
        Assert.True(selectedInvalid.IsFailure);
        Assert.Equal("ai.needs_invalid", selectedInvalid.Error?.Code);

        var complete = system.ReadCapturedState(state);
        Assert.True(complete.IsFailure);
        Assert.Equal("ai.needs_invalid", complete.Error?.Code);
    }

    [Fact]
    public void ASelectiveRead_StillValidatesStructureAndSelection()
    {
        var store = new EntityStore();
        var system = new EntityStoreSystem(store, Codecs());
        var other = new EntityId(Guid.Parse("22222222-2222-2222-2222-222222222222"));
        var malformed = Entity(other);
        malformed["future"] = true;
        var malformedState = State(Entity(Id), malformed);

        var invalid = system.ReadCapturedState(malformedState, [Id]);
        Assert.True(invalid.IsFailure);
        Assert.Equal("entity.restore_invalid_state", invalid.Error?.Code);

        var malformedComponent = Entity(other, Component("ai.needs", new JsonObject()));
        malformedComponent["components"]!.AsArray()[0]!.AsObject()["future"] = true;
        var invalidComponent = system.ReadCapturedState(
            State(Entity(Id), malformedComponent), [Id]);
        Assert.True(invalidComponent.IsFailure);
        Assert.Equal("entity.restore_invalid_state", invalidComponent.Error?.Code);

        var duplicateComponent = Entity(other,
            Component("ai.needs", new JsonObject()),
            Component("ai.needs", new JsonObject()));
        var duplicate = system.ReadCapturedState(
            State(Entity(Id), duplicateComponent), [Id]);
        Assert.True(duplicate.IsFailure);
        Assert.Equal("entity.restore_duplicate_component", duplicate.Error?.Code);

        var missing = system.ReadCapturedState(State(Entity(Id)), [EntityId.New()]);
        Assert.True(missing.IsFailure);
        Assert.Equal("entity.restore_invalid_state", missing.Error?.Code);

        var emptyId = system.ReadCapturedState(State(Entity(Id)), [default(EntityId)]);
        Assert.True(emptyId.IsFailure);
        Assert.Equal("entity.restore_invalid_state", emptyId.Error?.Code);

        var empty = system.ReadCapturedState(State(Entity(Id)), Array.Empty<EntityId>());
        Assert.True(empty.IsSuccess, empty.Error?.Message);
        Assert.Empty(empty.Value.Entities);
        Assert.Empty(store.All());
    }

    [Fact]
    public void ASelectiveRead_RoundTripsOnlyRequestedEntities()
    {
        var codecs = Codecs();
        var sourceStore = new EntityStore();
        var other = EntityId.New();
        Assert.True(sourceStore.AddEntity(Id).IsSuccess);
        Assert.True(sourceStore.AddEntity(other).IsSuccess);
        Assert.True(sourceStore.Add(Id, new Needs(50, 70)).IsSuccess);
        Assert.True(sourceStore.Add(other, new Needs(10, 20)).IsSuccess);
        var state = new EntityStoreSystem(sourceStore, codecs).CaptureState();
        Assert.NotNull(state);
        var system = new EntityStoreSystem(new EntityStore(), codecs);

        var selected = system.ReadCapturedState(state, [Id]);

        Assert.True(selected.IsSuccess, selected.Error?.Message);
        Assert.Equal([Id], selected.Value.Entities.Select(entity => entity.Info.Id).ToArray());
        var targetStore = new EntityStore();
        var target = new EntityStoreSystem(targetStore, codecs);
        Assert.True(target.RestoreSelected(selected.Value, [Id]).IsSuccess);
        Assert.Equal(new Needs(50, 70), targetStore.Get<Needs>(Id).Value);
        Assert.False(targetStore.Contains(other));
    }

    private static string State(params JsonObject[] entities)
        => new JsonObject { ["entities"] = new JsonArray(entities) }.ToJsonString();

    private static JsonObject Entity(EntityId id, params JsonObject[] components)
        => new()
        {
            ["id"] = id.Value.ToString("D"),
            ["definitionId"] = null,
            ["definitionVersion"] = 0,
            ["components"] = new JsonArray(components)
        };

    private static JsonObject Component(string key, JsonObject value)
        => new()
        {
            ["key"] = key,
            ["value"] = value
        };

    private static ComponentCodecRegistry Codecs()
    {
        var codecs = new ComponentCodecRegistry();
        Assert.True(codecs.Register(new NeedsCodec()).IsSuccess);
        return codecs;
    }

    private static CapturedEntityStoreState Capture(
        EntityInfo info,
        params CapturedComponentState[] components)
        => new([new CapturedEntityState(info, components)]);

    private static CapturedComponentState NeedsComponent(
        ComponentCodecRegistry codecs)
    {
        Assert.True(codecs.TryGetByKey(ContentId.Parse("ai.needs"), out var codec));
        return new CapturedComponentState(codec, new Needs(50, 70));
    }

    private sealed class ThrowingMetadataCodec : IComponentCodecEntry
    {
        public ContentId Key => ContentId.Parse("ai.needs");

        public Type ComponentType
            => throw new InvalidOperationException("Adversarial metadata failure.");

        public string Write(object component)
            => throw new InvalidOperationException("Adversarial metadata failure.");

        public Result<object> Read(string json)
            => throw new InvalidOperationException("Adversarial metadata failure.");
    }

    private sealed class ThrowingReadNeedsCodec : IComponentCodec<Needs>
    {
        public ContentId Key { get; } = ContentId.Parse("ai.needs");

        public string Write(Needs component)
            => new JsonObject { ["hunger"] = component.Hunger, ["energy"] = component.Energy }
                .ToJsonString();

        public Result<Needs> Read(string json)
            => throw new InvalidOperationException("Adversarial read failure.");
    }

    private sealed class ThrowingNeedsCodec : IComponentCodec<Needs>
    {
        public ContentId Key { get; } = ContentId.Parse("ai.needs");

        public string Write(Needs component)
            => throw new FormatException("Adversarial codec failure.");

        public Result<Needs> Read(string json)
            => Result<Needs>.Failure(new Error(
                "test.throwing_codec", "The adversarial codec cannot read.",
                ErrorSeverity.Error));
    }
}
