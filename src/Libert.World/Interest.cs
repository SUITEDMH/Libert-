using Libert.Core.Entities;
using Libert.Core.Identity;

namespace Libert.World;

/// <summary>
/// What is close enough to a focus point to stay loaded and simulated
/// (ARCH-007 §3.3: only simulate what the player can see). The distance
/// is the Chebyshev metric of the map cells, the focus is read from its
/// Location on every call, and an unreadable or absent focus fails open:
/// no focus means no filtering, never a frozen world.
/// </summary>
public static class Interest
{
    /// <summary>
    /// True when the point lies within the radius of the focus, or when
    /// there is no readable focus to filter with.
    /// </summary>
    public static bool IsNear(
        EntityStore store, EntityId? focus,
        WorldPosition point, long radiusCells)
    {
        ArgumentNullException.ThrowIfNull(store);
        return FocusPoint(store, focus) is not { } focusPoint
            || IsNear(focusPoint, point, radiusCells);
    }

    /// <summary>
    /// The same rule between two known points, for a caller that checks many
    /// points against one focus: reading the focus from the store on every
    /// call turned a walk over N entities into N extra component lookups.
    /// Distances are decimal, like the store-based overload: a tampered
    /// capture with extreme long values must not overflow the filter into a
    /// crash.
    /// </summary>
    public static bool IsNear(
        WorldPosition focus, WorldPosition point, long radiusCells)
    {
        var deltaX = Math.Abs((decimal)point.X - (decimal)focus.X);
        var deltaY = Math.Abs((decimal)point.Y - (decimal)focus.Y);
        return Math.Max(deltaX, deltaY)
            <= Math.Max(0m, (decimal)radiusCells);
    }

    /// <summary>
    /// Where the focus stands, or null when there is nothing to filter with:
    /// no focus, or a focus without a readable location. Callers that test many
    /// points read it once and pass the position to <see cref="IsNear"/>.
    /// </summary>
    public static WorldPosition? FocusPoint(EntityStore store, EntityId? focus)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (focus is not { } focusId)
            return null;

        var focusLocation = store.Get<Location>(focusId);
        return focusLocation.IsSuccess ? focusLocation.Value.Position : null;
    }
}
