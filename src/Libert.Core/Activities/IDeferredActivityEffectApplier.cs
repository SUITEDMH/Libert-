using Libert.Core.Time;

namespace Libert.Core.Activities;

/// <summary>
/// Explicit application port for a due deferred effect. Implementations live
/// outside Core and are supplied by the caller; none is registered implicitly.
/// Implementations must be transactional on refusal, failure and cancellation.
/// </summary>
public interface IDeferredActivityEffectApplier
{
    ActivityResult Apply(
        DeferredActivityEffect effect,
        SimulationInstant appliedAt,
        CancellationToken cancellationToken);
}
