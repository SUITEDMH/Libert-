using Libert.Core.Activities;
using Libert.Core.Identity;
using Libert.Core.Time;

namespace Libert.Core.Tests.Activities;

public sealed class DeferredActivityEffectApplierRegistryTests
{
    [Fact]
    public void Registry_IsExplicitAndRejectsDuplicateOrMissingAppliers()
    {
        var registry = new DeferredActivityEffectApplierRegistry();
        var id = ContentId.Parse("activity.harvest");
        var applier = new ProbeApplier();

        Assert.True(registry.Register(id, applier).IsSuccess);
        Assert.Same(applier, registry.Resolve(id).Value);
        Assert.Equal("activity.effect_duplicate_applier",
            registry.Register(id, new ProbeApplier()).Error?.Code);
        Assert.Equal("activity.effect_applier_missing",
            registry.Resolve(ContentId.Parse("activity.assign_job")).Error?.Code);
        Assert.Equal("activity.effect_invalid_id",
            registry.Resolve(default).Error?.Code);
    }

    private sealed class ProbeApplier : IDeferredActivityEffectApplier
    {
        public ActivityResult Apply(
            DeferredActivityEffect effect,
            SimulationInstant appliedAt,
            CancellationToken cancellationToken)
            => ActivityResult.Completed();
    }
}
