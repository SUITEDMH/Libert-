using System.Collections.Immutable;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;

namespace Libert.Characters.Tests;

public sealed class InheritancePlanTests
{
    private static readonly SimulationInstant BornAt = new(0);

    [Fact]
    public void SetEqual_PersistsTheSelectedRecipientsAndCanBeCleared()
    {
        var (store, owner, first, second) = Characters();
        var at = new SimulationInstant(10);

        var written = InheritancePlans.SetEqual(store, owner,
            [first, second], at);

        Assert.True(written.IsSuccess, written.Error?.Message);
        Assert.Equal(InheritanceDistributionMode.Equal, written.Value.Mode);
        Assert.Equal([first, second], written.Value.Beneficiaries
            .Select(beneficiary => beneficiary.Recipient).ToArray());
        Assert.All(written.Value.Beneficiaries,
            beneficiary => Assert.Equal(1, beneficiary.Weight));
        var read = InheritancePlans.Get(store, owner);
        Assert.True(read.IsSuccess, read.Error?.Message);
        Assert.Equal(first, read.Value!.Beneficiaries[0].Recipient);
        Assert.Equal(second, read.Value.Beneficiaries[1].Recipient);

        Assert.True(InheritancePlans.Clear(store, owner).IsSuccess);
        Assert.Null(InheritancePlans.Get(store, owner).Value);
        Assert.True(InheritancePlans.Clear(store, owner).IsSuccess);
    }

    [Fact]
    public void SetWeighted_PersistsCustomPositiveWeights()
    {
        var (store, owner, first, second) = Characters();

        var written = InheritancePlans.SetWeighted(store, owner,
            [new InheritanceBeneficiary(first, 1),
             new InheritanceBeneficiary(second, 3)], BornAt);

        Assert.True(written.IsSuccess, written.Error?.Message);
        Assert.Equal(InheritanceDistributionMode.Weighted, written.Value.Mode);
        Assert.Equal([1L, 3L], written.Value.Beneficiaries
            .Select(beneficiary => beneficiary.Weight).ToArray());
    }

    [Fact]
    public void Set_RefusesInvalidRecipientsWithoutReplacingThePlan()
    {
        var (store, owner, first, second) = Characters();
        Assert.True(InheritancePlans.SetEqual(store, owner, [first], BornAt)
            .IsSuccess);
        var before = InheritancePlans.Get(store, owner).Value!;
        var dead = CharacterFactory.Create(store, "Dead", BornAt).Value;
        Assert.True(History.Add(store, dead, BornAt,
            CharacterLife.DeathKind).IsSuccess);
        var unborn = CharacterFactory.Create(store, "Unborn",
            new SimulationInstant(100)).Value;

        Assert.Equal("inheritance.self_recipient",
            InheritancePlans.SetEqual(store, owner, [owner], BornAt).Error?.Code);
        Assert.Equal("inheritance.duplicate_recipient",
            InheritancePlans.SetEqual(store, owner, [first, first], BornAt).Error?.Code);
        Assert.Equal("inheritance.dead_character",
            InheritancePlans.SetEqual(store, owner, [dead], BornAt).Error?.Code);
        Assert.Equal("inheritance.not_born",
            InheritancePlans.SetEqual(store, owner, [unborn],
                new SimulationInstant(10)).Error?.Code);
        Assert.Equal("inheritance.invalid_weight",
            InheritancePlans.SetWeighted(store, owner,
                [new InheritanceBeneficiary(second, 0)], BornAt).Error?.Code);

        var after = InheritancePlans.Get(store, owner).Value!;
        Assert.Equal(before.Mode, after.Mode);
        Assert.Equal(before.Beneficiaries.ToArray(), after.Beneficiaries.ToArray());
    }

    [Fact]
    public void Set_RefusesADeadOwner()
    {
        var (store, owner, first, _) = Characters();
        Assert.True(History.Add(store, owner, BornAt,
            CharacterLife.DeathKind).IsSuccess);
        Assert.True(store.Set(owner, new VitalAttributes(0)).IsSuccess);

        var refused = InheritancePlans.SetEqual(store, owner, [first], BornAt);

        Assert.Equal("inheritance.dead_character", refused.Error?.Code);
        Assert.Null(InheritancePlans.Get(store, owner).Value);
    }

    [Fact]
    public void Codec_RoundTripsAndRefusesMalformedPlans()
    {
        var codec = new InheritancePlanCodec();
        var first = EntityId.New();
        var second = EntityId.New();
        var value = new InheritancePlan(
            ImmutableArray.Create(
                new InheritanceBeneficiary(first, 1),
                new InheritanceBeneficiary(second, 4)),
            InheritanceDistributionMode.Weighted);

        var read = codec.Read(codec.Write(value));

        Assert.True(read.IsSuccess, read.Error?.Message);
        Assert.Equal(value.Mode, read.Value.Mode);
        Assert.Equal(value.Beneficiaries.ToArray(), read.Value.Beneficiaries.ToArray());
        Assert.Equal(ContentId.Parse("character.inheritance_plan"), codec.Key);
        Assert.Equal("inheritance.plan_invalid", codec.Read("not json").Error?.Code);
        Assert.Equal("inheritance.plan_invalid", codec.Read("{}").Error?.Code);
        Assert.Equal("inheritance.plan_invalid", codec.Read(
            $"{{\"mode\":\"Equal\",\"beneficiaries\":[]}}").Error?.Code);
        Assert.Equal("inheritance.plan_invalid", codec.Read(
            $"{{\"mode\":\"Unknown\",\"beneficiaries\":[]}}").Error?.Code);
        Assert.Equal("inheritance.plan_invalid", codec.Read(
            $"{{\"mode\":\"Weighted\",\"beneficiaries\":[{{\"recipient\":\"{first}\",\"weight\":0}}]}}").Error?.Code);
        Assert.Equal("inheritance.plan_invalid", codec.Read(
            $"{{\"mode\":\"Equal\",\"beneficiaries\":[{{\"recipient\":\"{first}\",\"weight\":2}}]}}").Error?.Code);
        Assert.Throws<InvalidOperationException>(() => codec.Write(
            new InheritancePlan([], InheritanceDistributionMode.Equal)));
    }

    private static (EntityStore Store, EntityId Owner, EntityId First, EntityId Second)
        Characters()
    {
        var store = new EntityStore();
        var owner = CharacterFactory.Create(store, "Owner", BornAt).Value;
        var first = CharacterFactory.Create(store, "First", BornAt).Value;
        var second = CharacterFactory.Create(store, "Second", BornAt).Value;
        return (store, owner, first, second);
    }
}
