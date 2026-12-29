using System.Collections.Immutable;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;

namespace Libert.Characters.Tests;

public sealed class SuccessionAdversarialTests
{
    private static readonly SimulationInstant BornAt = new(0);

    [Fact]
    public void Transfer_RefusedHistoryFact_RollsBackEveryRoleAndDesignation()
    {
        var store = new EntityStore();
        var head = CharacterFactory.Create(
            store, "Head", new SimulationInstant(100)).Value;
        var heir = CharacterFactory.Create(store, "Heir", BornAt).Value;
        var family = Families.Create(store, "Dawn").Value;
        Assert.True(Families.Join(store, head, family, FamilyRole.Head).IsSuccess);
        Assert.True(Families.Join(store, heir, family).IsSuccess);
        Assert.True(Succession.Designate(
            store, family, heir, BornAt).IsSuccess);

        // A crafted history can pass its codec while predating the identity.
        // The service must refuse the fact and undo the earlier role writes.
        Assert.True(store.Set(head, new LifeHistory(
            ImmutableArray.Create(new HistoryEntry(
                BornAt, CharacterLife.DeathKind)))).IsSuccess);

        var result = Succession.TransferOnDeath(
            store, head, new SimulationInstant(50));

        Assert.True(result.IsFailure);
        Assert.Equal("history.before_birth", result.Error?.Code);
        Assert.Equal(FamilyRole.Head,
            Families.Membership(store, head).Value.Role);
        Assert.Equal(FamilyRole.Member,
            Families.Membership(store, heir).Value.Role);
        Assert.Equal(heir, Succession.Designation(store, family).Value!.Heir);
    }

    [Fact]
    public void Transfer_MultipleHeads_IsRefusedWithoutChoosingOne()
    {
        var store = new EntityStore();
        var first = CharacterFactory.Create(store, "First", BornAt).Value;
        var second = CharacterFactory.Create(store, "Second", BornAt).Value;
        var heir = CharacterFactory.Create(store, "Heir", BornAt).Value;
        var family = Families.Create(store, "Dawn").Value;
        Assert.True(Families.Join(store, first, family, FamilyRole.Head).IsSuccess);
        Assert.True(Families.Join(store, heir, family).IsSuccess);
        Assert.True(Succession.Designate(
            store, family, heir, BornAt).IsSuccess);
        // Simulate a tampered save that bypassed Families.Join's invariant.
        Assert.True(store.Add(second,
            new FamilyMembership(family, FamilyRole.Head)).IsSuccess);
        var at = new SimulationInstant(10);
        Assert.True(History.Add(store, first, at,
            CharacterLife.DeathKind).IsSuccess);

        var result = Succession.TransferOnDeath(store, first, at);

        Assert.True(result.IsFailure);
        Assert.Equal("family.multiple_heads", result.Error?.Code);
        Assert.Equal(FamilyRole.Head,
            Families.Membership(store, first).Value.Role);
        Assert.Equal(FamilyRole.Head,
            Families.Membership(store, second).Value.Role);
        Assert.Equal(FamilyRole.Member,
            Families.Membership(store, heir).Value.Role);
        Assert.Equal(heir, Succession.Designation(store, family).Value!.Heir);
    }
}
