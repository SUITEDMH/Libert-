using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Characters.Tests;

public sealed class RelationHardeningTests
{
    [Fact]
    public void Relations_DefaultLinks_AreRefusedWithoutMutation()
    {
        var store = new EntityStore();
        var from = CharacterFactory.Create(store, "Ayla", new SimulationInstant(1)).Value;
        var to = CharacterFactory.Create(store, "Tor", new SimulationInstant(1)).Value;
        Assert.True(store.Set(from, new SocialRelations(default)).IsSuccess);
        var version = store.StateVersion;

        AssertFailure(Relations.Outgoing(store, from), "character.relations_invalid");
        AssertFailure(Relations.Add(store, from, to, RelationKind.Friend),
            "character.relations_invalid");
        AssertFailure(Relations.Remove(store, from, to), "character.relations_invalid");
        AssertFailure(Relations.AreRelated(store, from, to), "character.relations_invalid");
        Assert.Equal(version, store.StateVersion);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Alliances_DefaultLinks_AreRefusedWithoutMutation(bool reverse)
    {
        var store = new EntityStore();
        var family = Families.Create(store, "Dawn").Value;
        var other = Families.Create(store, "Dusk").Value;
        var malformed = reverse ? other : family;
        Assert.True(store.Set(malformed, new FamilyAlliances(default)).IsSuccess);
        var version = store.StateVersion;

        AssertFailure(Alliances.Allies(store, family), "family.alliances_invalid");
        AssertFailure(Alliances.AreAllied(store, family, other), "family.alliances_invalid");
        AssertFailure(Alliances.Form(store, family, other, new SimulationInstant(2)),
            "family.alliances_invalid");
        AssertFailure(Alliances.Dissolve(store, family, other, new SimulationInstant(2)),
            "family.alliances_invalid");
        Assert.Equal(version, store.StateVersion);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Conflicts_DefaultLinks_AreRefusedWithoutMutation(bool reverse)
    {
        var store = new EntityStore();
        var family = Families.Create(store, "Dawn").Value;
        var other = Families.Create(store, "Dusk").Value;
        var malformed = reverse ? other : family;
        Assert.True(store.Set(malformed, new FamilyConflicts(default)).IsSuccess);
        var version = store.StateVersion;

        AssertFailure(Conflicts.ConflictPartners(store, family), "family.conflicts_invalid");
        AssertFailure(Conflicts.AreInConflict(store, family, other), "family.conflicts_invalid");
        AssertFailure(Conflicts.Declare(store, family, other, new SimulationInstant(2)),
            "family.conflicts_invalid");
        AssertFailure(Conflicts.Escalate(store, family, other, new SimulationInstant(2)),
            "family.conflicts_invalid");
        AssertFailure(Conflicts.Resolve(store, family, other, new SimulationInstant(2)),
            "family.conflicts_invalid");
        Assert.Equal(version, store.StateVersion);
    }

    [Fact]
    public void Relations_Remove_CraftedDuplicates_RemovesEveryMatchingLink()
    {
        var store = new EntityStore();
        var from = store.Create().Value;
        var to = store.Create().Value;
        var other = store.Create().Value;
        Assert.True(store.Set(from, new SocialRelations(
        [
            new RelationLink(to, RelationKind.Friend, 80),
            new RelationLink(other, RelationKind.Enemy, 20),
            new RelationLink(to, RelationKind.Enemy, 10),
        ])).IsSuccess);

        Assert.True(Relations.Remove(store, from, to).IsSuccess);

        var link = Assert.Single(Relations.Outgoing(store, from).Value);
        Assert.Equal(other, link.Other);
    }

    private static void AssertFailure(Result result, string code)
    {
        Assert.True(result.IsFailure);
        Assert.Equal(code, result.Error?.Code);
    }

    private static void AssertFailure<T>(Result<T> result, string code)
    {
        Assert.True(result.IsFailure);
        Assert.Equal(code, result.Error?.Code);
    }
}
