using System.Collections.Immutable;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Core.Activities;

/// <summary>Pure deadline calculation and deterministic due-effect selection.</summary>
public static class DeferredActivityEffectSchedule
{
    public static Result<SimulationInstant> DueAt(
        ActivityContext context,
        SimulationDuration delay)
    {
        if (!IsValidContext(context))
        {
            return Failure<SimulationInstant>("activity.invalid_context",
                "A valid activity context is required.");
        }
        if (delay.IsNegative)
        {
            return Failure<SimulationInstant>("activity.effect_invalid_delay",
                "A deferred effect delay cannot be negative.");
        }

        try
        {
            return Result<SimulationInstant>.Success(context.Instant + delay);
        }
        catch (OverflowException exception)
        {
            return Result<SimulationInstant>.Failure(Error.FromException(
                "activity.effect_deadline_overflow",
                "The deferred effect deadline exceeds the simulation clock.",
                ErrorSeverity.Critical, exception));
        }
    }

    public static bool IsDue(
        DeferredActivityEffect effect,
        SimulationInstant instant)
    {
        ArgumentNullException.ThrowIfNull(effect);
        if (instant.Ticks < 0)
            throw new ArgumentOutOfRangeException(nameof(instant),
                "A selection instant cannot be negative.");
        return instant.Ticks >= effect.DueAt.Ticks;
    }

    /// <summary>
    /// Returns only due effects, ordered by deadline and then stable event ID.
    /// The input sequence is never mutated and no effect is executed here.
    /// </summary>
    public static Result<ImmutableArray<DeferredActivityEffect>> GetDue(
        IEnumerable<DeferredActivityEffect> effects,
        SimulationInstant instant)
    {
        ArgumentNullException.ThrowIfNull(effects);
        if (instant.Ticks < 0)
        {
            return Failure<ImmutableArray<DeferredActivityEffect>>(
                "activity.effect_invalid_instant",
                "A selection instant cannot be negative.");
        }

        var all = new List<DeferredActivityEffect>();
        var ids = new HashSet<EventId>();
        try
        {
            foreach (var effect in effects)
            {
                if (effect is null)
                {
                    return Failure<ImmutableArray<DeferredActivityEffect>>(
                        "activity.effect_invalid_entry",
                        "An effect sequence cannot contain null.");
                }
                if (!ids.Add(effect.Id))
                {
                    return Failure<ImmutableArray<DeferredActivityEffect>>(
                        "activity.effect_duplicate_id",
                        $"Duplicate deferred effect ID '{effect.Id.Value}'.");
                }
                all.Add(effect);
            }
        }
        catch (Exception exception)
        {
            return Result<ImmutableArray<DeferredActivityEffect>>.Failure(
                Error.FromException(
                    "activity.effect_selection_failed",
                    "The deferred effect sequence could not be read.",
                    ErrorSeverity.Critical, exception));
        }

        var due = all
            .Where(effect => effect.DueAt.Ticks <= instant.Ticks)
            .OrderBy(effect => effect.DueAt.Ticks)
            .ThenBy(effect => effect.Id.Value)
            .ToImmutableArray();
        return Result<ImmutableArray<DeferredActivityEffect>>.Success(due);
    }

    private static bool IsValidContext(ActivityContext context)
        => context.Definition is not null
            && !context.SessionId.IsEmpty
            && !context.Actor.IsEmpty
            && context.Instant.Ticks >= 0
            && (context.Target is not { } target || !target.IsEmpty);

    private static Result<T> Failure<T>(string code, string message)
        => Result<T>.Failure(new Error(code, message, ErrorSeverity.Error));
}
