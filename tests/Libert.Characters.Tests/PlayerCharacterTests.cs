using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;

namespace Libert.Characters.Tests;

public sealed class PlayerCharacterTests
{
    private static readonly SimulationInstant BornAt = new(0);

    [Fact]
    public void PlayerCreation_PersistsTheMarkerWithoutUsingTheNameAsIdentity()
    {
        var store = new EntityStore();
        var player = CharacterFactory.Create(
            store, "habitant", BornAt, isPlayer: true);
        var other = CharacterFactory.Create(store, "habitant", BornAt);

        Assert.True(player.IsSuccess);
        Assert.True(other.IsSuccess);
        Assert.NotEqual(player.Value, other.Value);
        Assert.Equal(2, CharacterLookup.All(store, "habitant").Length);

        var resolved = CharacterLookup.Player(store);
        Assert.True(resolved.IsSuccess, resolved.Error?.Message);
        Assert.Equal(player.Value, resolved.Value);
    }

    [Fact]
    public void LegacyNameFallback_IsExplicitAndOnlyUsedWhenTheMarkerIsAbsent()
    {
        var store = new EntityStore();
        var player = CharacterFactory.Create(store, "habitant", BornAt).Value;
        _ = CharacterFactory.Create(store, "autre", BornAt);

        var resolved = CharacterLookup.PlayerOrLegacyName(
            store, "habitant", out var usedLegacyName);

        Assert.True(resolved.IsSuccess, resolved.Error?.Message);
        Assert.True(usedLegacyName);
        Assert.Equal(player, resolved.Value);
        Assert.Empty(store.With<PlayerCharacter>());

        Assert.True(store.Add(player, new PlayerCharacter()).IsSuccess);
        var modern = CharacterLookup.PlayerOrLegacyName(
            store, "nom qui ne correspond pas", out usedLegacyName);
        Assert.True(modern.IsSuccess, modern.Error?.Message);
        Assert.False(usedLegacyName);
        Assert.Equal(player, modern.Value);
    }

    [Fact]
    public void LegacyNameFallback_RefusesAnAmbiguousName()
    {
        var store = new EntityStore();
        _ = CharacterFactory.Create(store, "habitant", BornAt).Value;
        _ = CharacterFactory.Create(store, "habitant", BornAt).Value;

        var resolved = CharacterLookup.PlayerOrLegacyName(
            store, "habitant", out var usedLegacyName);

        Assert.True(resolved.IsFailure);
        Assert.Equal("character.name_ambiguous", resolved.Error?.Code);
        Assert.False(usedLegacyName);
        Assert.Empty(store.With<PlayerCharacter>());
    }

    [Fact]
    public void PlayerMarker_OnANonCharacter_IsRefusedInsteadOfLegacyFallback()
    {
        var store = new EntityStore();
        var entity = store.Create().Value;
        Assert.True(store.Add(entity, new PlayerCharacter()).IsSuccess);
        _ = CharacterFactory.Create(store, "habitant", BornAt).Value;

        var resolved = CharacterLookup.PlayerOrLegacyName(
            store, "habitant", out var usedLegacyName);

        Assert.True(resolved.IsFailure);
        Assert.Equal("character.player_invalid", resolved.Error?.Code);
        Assert.False(usedLegacyName);
    }

    [Fact]
    public void PlayerCharacterCodec_RoundTripsAndRejectsUnknownShapes()
    {
        var codec = new PlayerCharacterCodec();
        var read = codec.Read(codec.Write(new PlayerCharacter()));

        Assert.True(read.IsSuccess, read.Error?.Message);
        Assert.Equal("character.player", codec.Key.Value);
        Assert.Equal("character.player_invalid", codec.Read("not json").Error?.Code);
        Assert.Equal("character.player_invalid", codec.Read("{}").Error?.Code);
        Assert.Equal("character.player_invalid", codec.Read("{\"player\":false}").Error?.Code);
        Assert.Equal("character.player_invalid",
            codec.Read("{\"player\":true,\"extra\":1}").Error?.Code);
        Assert.Equal("character.player_invalid",
            codec.Read("{\"player\":true,\"player\":true}").Error?.Code);
    }
}
