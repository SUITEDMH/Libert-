using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;
using Libert.Characters;
using Xunit;

namespace Libert.Characters.Tests;

/// <summary>
/// Finding the player back in a restored store. The interesting cases are the
/// refusals: a name nobody carries, and a name two characters share, where the
/// resume must not choose one of them and call it the player.
/// </summary>
public sealed class CharacterLookupTests
{
    private static EntityStore StoreWith(params string[] names)
    {
        var store = new EntityStore();
        foreach (var name in names)
            Assert.True(CharacterFactory.Create(store, name,
                new SimulationInstant(0)).IsSuccess);
        return store;
    }

    [Fact]
    public void ANameCarriedOnce_IsFound()
    {
        var store = StoreWith("Ada", "Bran");

        var found = CharacterLookup.Named(store, "Ada");

        Assert.True(found.IsSuccess, found.Error?.Message);
        var identity = store.Get<CharacterIdentity>(found.Value);
        Assert.True(identity.IsSuccess);
        Assert.Equal("Ada", identity.Value.Name);
    }

    [Fact]
    public void ANameNobodyCarries_IsRefused()
    {
        var store = StoreWith("Ada", "Bran");

        var found = CharacterLookup.Named(store, "Cyrus");

        Assert.True(found.IsFailure);
        Assert.Equal("character.not_found", found.Error?.Code);
    }

    /// <summary>
    /// Two characters with the same name: refused, never a coin flip. This is the
    /// case the resume would get wrong silently, so it gets its own test.
    /// </summary>
    [Fact]
    public void ANameCarriedTwice_IsRefusedInsteadOfChosen()
    {
        var store = StoreWith("Ada", "Ada");

        var found = CharacterLookup.Named(store, "Ada");

        Assert.True(found.IsFailure);
        Assert.Equal("character.name_ambiguous", found.Error?.Code);
        Assert.Equal(2, CharacterLookup.All(store, "Ada").Length);
    }

    [Fact]
    public void TheNameMustMatchExactly()
    {
        var store = StoreWith("Ada");

        Assert.True(CharacterLookup.Named(store, "ada").IsFailure);
        Assert.True(CharacterLookup.Named(store, "Ada ").IsFailure);
        Assert.True(CharacterLookup.Named(store, string.Empty).IsFailure);
    }

    /// <summary>
    /// Entities that are not characters (a zone, an object) carry no identity and
    /// are simply not candidates, instead of breaking the search.
    /// </summary>
    [Fact]
    public void EntitiesWithoutAnIdentity_AreIgnored()
    {
        var store = StoreWith("Ada");
        Assert.True(store.Create().IsSuccess);
        Assert.True(store.Create().IsSuccess);

        var found = CharacterLookup.Named(store, "Ada");

        Assert.True(found.IsSuccess, found.Error?.Message);
        Assert.Single(CharacterLookup.All(store, "Ada"));
    }

    [Fact]
    public void AnEmptyStore_FindsNobody()
    {
        var found = CharacterLookup.Named(new EntityStore(), "Ada");

        Assert.True(found.IsFailure);
        Assert.Equal("character.not_found", found.Error?.Code);
    }

}
