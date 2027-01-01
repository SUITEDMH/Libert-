using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;

namespace Libert.Characters.Tests;

public sealed class InheritanceFamilyBeneficiaryTests
{
    private static readonly SimulationInstant BornAt = new(0);

    [Fact]
    public void SetWeighted_AcceptsAFamilyAlongsideAPerson()
    {
        var store = new EntityStore();
        var owner = CharacterFactory.Create(store, "Owner", BornAt).Value;
        var person = CharacterFactory.Create(store, "Person", BornAt).Value;
        var family = Families.Create(store, "Dawn").Value;

        var written = InheritancePlans.SetWeighted(store, owner,
            [new InheritanceBeneficiary(family, 2),
             new InheritanceBeneficiary(person, 1)], BornAt);

        Assert.True(written.IsSuccess, written.Error?.Message);
        Assert.Equal([family, person], written.Value.Beneficiaries
            .Select(beneficiary => beneficiary.Recipient).ToArray());
        Assert.Equal([2L, 1L], written.Value.Beneficiaries
            .Select(beneficiary => beneficiary.Weight).ToArray());
    }

    [Fact]
    public void SetEqual_AlsoAcceptsAFamilyBeneficiary()
    {
        var store = new EntityStore();
        var owner = CharacterFactory.Create(store, "Owner", BornAt).Value;
        var person = CharacterFactory.Create(store, "Person", BornAt).Value;
        var family = Families.Create(store, "Dawn").Value;

        var written = InheritancePlans.SetEqual(store, owner,
            [family, person], BornAt);

        Assert.True(written.IsSuccess, written.Error?.Message);
        Assert.Equal(InheritanceDistributionMode.Equal, written.Value.Mode);
        Assert.Equal([family, person], written.Value.Beneficiaries
            .Select(beneficiary => beneficiary.Recipient).ToArray());
        Assert.All(written.Value.Beneficiaries,
            beneficiary => Assert.Equal(1, beneficiary.Weight));
    }

    [Fact]
    public void SetWeighted_RefusesAPlainEntityWithoutReplacingThePlan()
    {
        var store = new EntityStore();
        var owner = CharacterFactory.Create(store, "Owner", BornAt).Value;
        var person = CharacterFactory.Create(store, "Person", BornAt).Value;
        var plain = store.Create().Value;
        Assert.True(InheritancePlans.SetEqual(store, owner, [person], BornAt).IsSuccess);
        var before = InheritancePlans.Get(store, owner).Value!;

        var refused = InheritancePlans.SetWeighted(store, owner,
            [new InheritanceBeneficiary(plain, 2)], BornAt);

        Assert.Equal("inheritance.not_a_character", refused.Error?.Code);
        var after = InheritancePlans.Get(store, owner).Value!;
        Assert.Equal(before.Mode, after.Mode);
        Assert.Equal(before.Beneficiaries.ToArray(), after.Beneficiaries.ToArray());
    }
}
