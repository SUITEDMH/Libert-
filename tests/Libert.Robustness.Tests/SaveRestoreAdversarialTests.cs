using System.Text.Json.Nodes;
using Libert.AI;
using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Simulation.Entities;
using Libert.World;
using Xunit;

namespace Libert.Robustness.Tests;

/// <summary>
/// Fourth robustness wave, refusals angle: a save that is refused, and a restore
/// that is refused. The promise under attack is the one that costs the most when
/// it breaks: a refusal leaves the store exactly as it was. These are not more
/// examples of the same cases; they generate payloads, sweep a capture byte by
/// byte, and look for the one path where validation and application disagree.
/// </summary>
public sealed class SaveRestoreAdversarialTests
{
    private static ComponentCodecRegistry Codecs()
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

    private static readonly EntityId First =
        new(Guid.Parse("11111111-1111-1111-1111-111111111111"));

    private static readonly EntityId Second =
        new(Guid.Parse("22222222-2222-2222-2222-222222222222"));

    private static EntityStore StoreWith(EntityId id, int hunger = 80)
    {
        var store = new EntityStore();
        Assert.True(store.AddEntity(id).IsSuccess);
        Assert.True(store.Add(id, new Needs(hunger, 70)).IsSuccess);
        Assert.True(store.Add(id, new Location(new WorldPosition(5, 6))).IsSuccess);
        return store;
    }

    /// <summary>A real capture, used as the material every attack starts from.</summary>
    private static string Capture(int entities = 1)
    {
        var store = new EntityStore();
        for (var index = 0; index < entities; index++)
        {
            var id = new EntityId(Guid.Parse(
                $"{index + 1:x8}-0000-0000-0000-000000000000"));
            Assert.True(store.AddEntity(id).IsSuccess);
            Assert.True(store.Add(id, new Needs(50 + index, 70)).IsSuccess);
        }

        var captured = new EntityStoreSystem(store, Codecs()).CaptureState();
        Assert.NotNull(captured);
        return captured!;
    }

    private static string Tamper(string json, Action<JsonObject> edit)
    {
        var root = JsonNode.Parse(json) as JsonObject;
        Assert.NotNull(root);
        edit(root!);
        return root!.ToJsonString();
    }

    private static JsonArray Entities(JsonObject root)
    {
        Assert.NotNull(root["entities"]);
        return root["entities"]!.AsArray();
    }

    /// <summary>
    /// The attack: a payload that passes every check of the reading pass and
    /// fails only when it is applied. The first entity is fine, the second has an
    /// empty id, which EntityStore refuses. If the restore applies as it reads,
    /// the store keeps the first one and the refusal has half happened.
    /// </summary>
    [Fact]
    public void APayloadFailingOnlyWhenApplied_LeavesNoHalfRestoredStore()
    {
        var payload = Tamper(Capture(entities: 2), root =>
        {
            var entities = Entities(root);
            entities[1]!["id"] = Guid.Empty.ToString();
        });

        var store = new EntityStore();
        var restored = new EntityStoreSystem(store, Codecs()).RestoreState(payload);

        Assert.True(restored.IsFailure);
        Assert.Equal(0, store.Count);
    }

    /// <summary>
    /// A refusal during the reading pass must leave the store empty too, whatever
    /// the position of the offending entity: first, middle, last.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(4)]
    public void ABadEntityAnywhereInThePayload_LeavesTheStoreEmpty(int position)
    {
        var payload = Tamper(Capture(entities: 5), root =>
        {
            var entities = Entities(root);
            entities[position]!["definitionVersion"] = "not a number";
        });

        var store = new EntityStore();
        var restored = new EntityStoreSystem(store, Codecs()).RestoreState(payload);

        Assert.True(restored.IsFailure);
        Assert.Equal("entity.restore_invalid_state", restored.Error?.Code);
        Assert.Equal(0, store.Count);
    }

    /// <summary>
    /// Truncating a real capture, every eleventh character: no exception may
    /// escape, and a refusal may not leave anything behind. This is a sweep, not
    /// a random draw, so a failure can be replayed at the same length.
    /// </summary>
    [Fact]
    public void ATruncationSweep_NeverEscapesAnExceptionAndNeverLeavesHalfAStore()
    {
        var full = Capture(entities: 3);
        var refused = 0;
        var accepted = 0;

        for (var length = 0; length <= full.Length; length += 11)
        {
            var store = new EntityStore();
            var restored = new EntityStoreSystem(store, Codecs())
                .RestoreState(full[..length]);

            if (restored.IsSuccess)
            {
                accepted++;
                Assert.True(store.Count > 0, $"succes sans entite a la longueur {length}");
            }
            else
            {
                refused++;
                Assert.Equal(0, store.Count);
            }
        }

        Assert.True(refused > 0, "aucune troncature refusee : le balayage ne prouve rien");
        Assert.True(accepted < refused / 10,
            $"trop de troncatures acceptees ({accepted} sur {refused} refus)");
    }

    /// <summary>
    /// A valid payload into a store that already holds something is refused, not
    /// merged, and the existing content is untouched.
    /// </summary>
    [Fact]
    public void AValidPayloadIntoANonEmptyStore_IsRefusedAndChangesNothing()
    {
        var store = StoreWith(Second, hunger: 42);
        var before = new EntityStoreSystem(store, Codecs()).CaptureState();

        var restored = new EntityStoreSystem(store, Codecs()).RestoreState(Capture());
        Assert.True(restored.IsFailure);
        Assert.Equal("entity.restore_invalid_state", restored.Error?.Code);

        Assert.Equal(1, store.Count);
        Assert.Equal(before, new EntityStoreSystem(store, Codecs()).CaptureState());
    }

    /// <summary>
    /// A payload that is dangerous as well as invalid into a non-empty store: the
    /// order of the refusals matters, and the store must come out untouched.
    /// </summary>
    [Fact]
    public void ADangerousPayloadIntoANonEmptyStore_TouchesNothingAtAll()
    {
        var store = StoreWith(Second, hunger: 42);
        var payload = Tamper(Capture(), root =>
        {
            var component = Entities(root)[0]!["components"]!.AsArray()[0]!.AsObject();
            component["key"] = "unknown.component";
        });

        var restored = new EntityStoreSystem(store, Codecs()).RestoreState(payload);

        Assert.True(restored.IsFailure);
        Assert.Equal(1, store.Count);
        Assert.True(store.Get<Needs>(Second).IsSuccess);
    }

    [Fact]
    public void ADuplicateEntityIdInThePayload_LeavesTheStoreEmpty()
    {
        var payload = Tamper(Capture(entities: 2), root =>
        {
            var entities = Entities(root);
            entities[1]!["id"] = entities[0]!["id"]!.GetValue<string>();
        });

        var store = new EntityStore();
        var restored = new EntityStoreSystem(store, Codecs()).RestoreState(payload);

        Assert.True(restored.IsFailure);
        Assert.Equal("entity.restore_duplicate_id", restored.Error?.Code);
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public void AnUnknownComponentKey_LeavesTheStoreEmpty()
    {
        var payload = Tamper(Capture(entities: 2), root =>
        {
            var component = Entities(root)[1]!["components"]!.AsArray()[0]!.AsObject();
            component["key"] = "character.ghost";
        });

        var store = new EntityStore();
        var restored = new EntityStoreSystem(store, Codecs()).RestoreState(payload);

        Assert.True(restored.IsFailure);
        Assert.Equal("entity.restore_unknown_component", restored.Error?.Code);
        Assert.Equal(0, store.Count);
    }

    /// <summary>
    /// A capture read back must be the very same capture: order, values, shape.
    /// Anything else would make two saves of the same session differ.
    /// </summary>
    [Fact]
    public void ACaptureSurvivesARoundTripUnchanged()
    {
        var original = Capture(entities: 4);
        var store = new EntityStore();
        Assert.True(new EntityStoreSystem(store, Codecs()).RestoreState(original).IsSuccess);

        var again = new EntityStoreSystem(store, Codecs()).CaptureState();

        Assert.Equal(original, again);
    }

    /// <summary>
    /// Restoring twice refuses the second one and keeps the first state: a restore
    /// is not a merge, and not a redo either.
    /// </summary>
    [Fact]
    public void RestoringTheSameCaptureTwice_KeepsTheFirstOne()
    {
        var capture = Capture();
        var store = new EntityStore();
        var system = new EntityStoreSystem(store, Codecs());

        Assert.True(system.RestoreState(capture).IsSuccess);
        var afterFirst = system.CaptureState();

        var second = system.RestoreState(capture);
        Assert.True(second.IsFailure);
        Assert.Equal("entity.restore_invalid_state", second.Error?.Code);
        Assert.Equal(afterFirst, system.CaptureState());
    }

    /// <summary>
    /// Nothing to keep is not a failure: an empty store captures null, and a null
    /// state restores to an empty store. Pinned so that "null means empty" stays
    /// a decision instead of becoming an accident.
    /// </summary>
    [Fact]
    public void AnEmptyStore_CapturesNull_AndThatNullRestores()
    {
        var empty = new EntityStore();
        Assert.Null(new EntityStoreSystem(empty, Codecs()).CaptureState());

        var store = new EntityStore();
        Assert.True(new EntityStoreSystem(store, Codecs()).RestoreState(null).IsSuccess);
        Assert.Equal(0, store.Count);
    }

    /// <summary>
    /// A component the registry does not know stops the capture: losing it quietly
    /// would make the save lie about the session.
    /// </summary>
    [Fact]
    public void AComponentWithNoCodec_StopsTheCapture()
    {
        var store = new EntityStore();
        var id = store.Create();
        Assert.True(id.IsSuccess);

        var partial = new ComponentCodecRegistry();
        Assert.True(partial.Register(new NeedsCodec()).IsSuccess);
        Assert.True(store.Add(id.Value, new Needs(10, 10)).IsSuccess);
        Assert.True(store.Add(id.Value, new Location(new WorldPosition(1, 2))).IsSuccess);

        // Encoding throws rather than dropping the component, and the scheduler
        // turns that into a refused save: losing a component quietly would make
        // the save lie about the session.
        var system = new EntityStoreSystem(store, partial);
        var raw = system.CaptureRawState();
        Assert.NotNull(raw);
        Assert.Throws<InvalidOperationException>(() => system.EncodeState(raw!));

        // The store itself is untouched by the refusal: capture reads, it does not move.
        Assert.Equal(1, store.Count);
        Assert.True(store.Get<Location>(id.Value).IsSuccess);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("{\"entities\":{}}")]
    [InlineData("{\"entities\":[null]}")]
    [InlineData("{\"entities\":[[]]}")]
    public void AnUnusablePayload_IsRefusedAndLeavesTheStoreEmpty(string payload)
    {
        var store = new EntityStore();
        var restored = new EntityStoreSystem(store, Codecs()).RestoreState(payload);

        Assert.True(restored.IsFailure);
        Assert.Equal("entity.restore_invalid_state", restored.Error?.Code);
        Assert.Equal(0, store.Count);
    }
}
