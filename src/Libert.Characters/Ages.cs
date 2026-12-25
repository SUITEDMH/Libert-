using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Characters;

/// <summary>
/// Age of a character, derived from the birth instant stamped on the
/// identity: no age component to keep in sync, one rule for everyone.
/// A simulated year is365 simulated days of clock time; the lifespan
/// rules that consume it live with the era systems (ARCH-001 §9).
/// </summary>
public static class Ages
{
    /// <summary>Simulated ticks of one year.</summary>
    public const long TicksPerYear = TimeSpan.TicksPerDay * 365;

    /// <summary>
    /// Whole years lived at the given instant. Refuses an entity without
    /// an identity and an instant before the birth.
    /// </summary>
    public static Result<int> Years(
        EntityStore store, EntityId character, SimulationInstant at)
    {
        ArgumentNullException.ThrowIfNull(store);

        var identity = store.Get<CharacterIdentity>(character);
        if (identity.IsFailure)
            return Result<int>.Failure(identity.Error!);
        if (at.Ticks < identity.Value.BornAt.Ticks)
            return Result<int>.Failure(new Error(
                "age.before_birth",
                $"Instant {at.Ticks} predates the birth of '{character}'.",
                ErrorSeverity.Error));

        var lived = at.Ticks - identity.Value.BornAt.Ticks;
        return Result<int>.Success((int)(lived / TicksPerYear));
    }
}
