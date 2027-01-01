using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;
using Libert.Economy;
using Libert.Simulation.Entities;

namespace Libert.Composition.Tests;

public sealed class InheritanceRestoreTests
{
    [Fact]
    public void CaptureAndRestore_PreservesThePlanAndSettlementMarker()
    {
        var codecs = SessionCodecs.Build();
        var source = new EntityStore();
        var owner = CharacterFactory.Create(source, "Owner",
            SimulationInstant.Zero).Value;
        var recipient = CharacterFactory.Create(source, "Recipient",
            SimulationInstant.Zero).Value;
        Assert.True(InheritancePlans.SetWeighted(source, owner,
            [new InheritanceBeneficiary(recipient, 2)],
            SimulationInstant.Zero).IsSuccess);
        Assert.True(source.Add(owner,
            new InheritanceSettlement(new SimulationInstant(50))).IsSuccess);
        var captured = new EntityStoreSystem(source, codecs).CaptureState();
        Assert.NotNull(captured);
        var target = new EntityStore();
        var restoredSystem = new EntityStoreSystem(target, codecs);

        var restored = restoredSystem.RestoreState(captured);

        Assert.True(restored.IsSuccess, restored.Error?.Message);
        var plan = InheritancePlans.Get(target, owner);
        Assert.True(plan.IsSuccess, plan.Error?.Message);
        Assert.Equal(InheritanceDistributionMode.Weighted, plan.Value!.Mode);
        Assert.Equal(recipient, plan.Value.Beneficiaries[0].Recipient);
        Assert.Equal(2, plan.Value.Beneficiaries[0].Weight);
        Assert.Equal(new SimulationInstant(50),
            target.Get<InheritanceSettlement>(owner).Value.SettledAt);
        Assert.Equal(captured, restoredSystem.CaptureState());
    }

    [Fact]
    public void CaptureAndRestore_PreservesMixedFamilyAndPersonBeneficiaries()
    {
        var codecs = SessionCodecs.Build();
        var source = new EntityStore();
        var owner = CharacterFactory.Create(source, "Owner",
            SimulationInstant.Zero).Value;
        var recipient = CharacterFactory.Create(source, "Recipient",
            SimulationInstant.Zero).Value;
        var family = Families.Create(source, "Dawn").Value;
        Assert.True(InheritancePlans.SetWeighted(source, owner,
            [new InheritanceBeneficiary(family, 3),
             new InheritanceBeneficiary(recipient, 4)],
            SimulationInstant.Zero).IsSuccess);
        var captured = new EntityStoreSystem(source, codecs).CaptureState();
        Assert.NotNull(captured);
        var target = new EntityStore();
        var restoredSystem = new EntityStoreSystem(target, codecs);

        var restored = restoredSystem.RestoreState(captured);

        Assert.True(restored.IsSuccess, restored.Error?.Message);
        var plan = InheritancePlans.Get(target, owner);
        Assert.True(plan.IsSuccess, plan.Error?.Message);
        Assert.Equal(InheritanceDistributionMode.Weighted, plan.Value!.Mode);
        Assert.Equal([family, recipient], plan.Value.Beneficiaries
            .Select(beneficiary => beneficiary.Recipient).ToArray());
        Assert.Equal([3L, 4L], plan.Value.Beneficiaries
            .Select(beneficiary => beneficiary.Weight).ToArray());
        Assert.Equal(captured, restoredSystem.CaptureState());
    }
}
