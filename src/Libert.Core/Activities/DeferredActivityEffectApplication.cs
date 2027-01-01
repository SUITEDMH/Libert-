using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Core.Activities;

/// <summary>Validates and explicitly applies one due deferred effect.</summary>
public static class DeferredActivityEffectApplication
{
    public static ActivityResult Apply(
        DeferredActivityEffect effect,
        SimulationInstant appliedAt,
        IDeferredActivityEffectApplier applier,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(effect);
        ArgumentNullException.ThrowIfNull(applier);

        if (appliedAt.Ticks < 0)
        {
            return ActivityResult.Refused(MakeError(
                "activity.effect_invalid_instant",
                "An application instant cannot be negative."));
        }
        if (cancellationToken.IsCancellationRequested)
            return Cancelled();
        if (!DeferredActivityEffectSchedule.IsDue(effect, appliedAt))
        {
            return ActivityResult.Refused(MakeError(
                "activity.effect_not_due",
                "The deferred effect is not due at the requested instant."));
        }

        try
        {
            var result = applier.Apply(effect, appliedAt, cancellationToken);
            return result is null
                ? ActivityResult.Failed(MakeError(
                    "activity.effect_application_failed",
                    "The deferred effect applier returned no result."))
                : result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Cancelled();
        }
        catch (Exception exception)
        {
            return ActivityResult.Failed(Error.FromException(
                "activity.effect_application_failed",
                "The deferred effect application failed.",
                ErrorSeverity.Critical, exception));
        }
    }

    private static ActivityResult Cancelled()
        => ActivityResult.Refused(MakeError(
            "activity.effect_cancelled",
            "The deferred effect application was cancelled."));

    private static Error MakeError(string code, string message)
        => new(code, message, ErrorSeverity.Error);
}
