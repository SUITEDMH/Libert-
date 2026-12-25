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
        if (focus is not { } focusId)
            return true;

        var focusLocation = store.Get<Location>(focusId);
        if (focusLocation.IsFailure)
            return true;

        // Decimal distances: a tampered capture with extreme long
        // values must not overflow the filter into a crash.
        var focusPoint = focusLocation.Value.Position;
        var deltaX = Math.Abs((decimal)point.X - (decimal)focusPoint.X);
        var deltaY = Math.Abs((decimal)point.Y - (decimal)focusPoint.Y);
        return Math.Max(deltaX, deltaY)
            <= Math.Max(0m, (decimal)radiusCells);
    }
}
