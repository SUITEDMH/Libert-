using Libert.Core.Entities;
using Libert.Core.Results;

namespace Libert.World;

/// <summary>
/// Whether one whole-cell step may be taken. The rule lived in the host, where it
/// could not be tested; it is here now, next to the zones it consults.
/// </summary>
/// <remarks>
/// Two refusals the host did not make, and both are visible in play: a step that
/// jumps several cells (a slow frame used to teleport the player across a wall,
/// because only the arrival cell was checked), and a diagonal step that squeezes
/// between two blocked cells, which contradicts the promise that the character never
/// occupies any part of a forbidden cell.
/// </remarks>
public static class Steps
{
    /// <summary>
    /// True when the step may be taken: one cell at most, arrival cell walkable, and
    /// for a diagonal, both side cells walkable too. A refusal carries its reason,
    /// so the host can say what stopped the player instead of "impossible".
    /// </summary>
    public static Result<bool> IsAllowed(
        EntityStore store, WorldPosition from, WorldPosition to)
    {
        ArgumentNullException.ThrowIfNull(store);

        // The coordinates are longs, but their difference is not: min to max
        // must be measured without wrapping before the one-cell rule is applied.
        var dx = (Int128)to.X - from.X;
        var dy = (Int128)to.Y - from.Y;
        if (dx == 0 && dy == 0)
            return Failure("world.step_onto_itself", "A step must change the cell.");

        if (dx < -1 || dx > 1 || dy < -1 || dy > 1)
            return Failure("world.step_too_far",
                $"A step goes to an adjacent cell, not from ({from.X}, {from.Y}) "
                + $"to ({to.X}, {to.Y}).");

        var arrival = IsCellFree(store, to);
        if (arrival.IsFailure)
            return Result<bool>.Failure(arrival.Error!);
        if (!arrival.Value)
            return Result<bool>.Success(false);

        if (dx == 0 || dy == 0)
            return Result<bool>.Success(true);

        // A diagonal crosses the corner of two cells: the character must not clip
        // through a blocked one to save a step.
        foreach (var side in new[]
                 {
                     new WorldPosition(to.X, from.Y),
                     new WorldPosition(from.X, to.Y)
                 })
        {
            var free = IsCellFree(store, side);
            if (free.IsFailure)
                return Result<bool>.Failure(free.Error!);
            if (!free.Value)
                return Failure("world.corner_blocked",
                    $"The diagonal step from ({from.X}, {from.Y}) to ({to.X}, {to.Y}) "
                    + $"crosses the blocked cell ({side.X}, {side.Y}).");
        }

        return Result<bool>.Success(true);
    }

    /// <summary>
    /// True when a cell may be occupied at all, without asking how one gets there.
    /// The 3D room hands back a position taken somewhere else; it must pass the same
    /// rule as a step, or a player could come back into a wall.
    /// </summary>
    public static Result<bool> IsCellFree(EntityStore store, WorldPosition cell)
    {
        ArgumentNullException.ThrowIfNull(store);

        var blocked = Zones.IsBlocked(store, cell);
        if (blocked.IsFailure)
            return Result<bool>.Failure(blocked.Error!);
        return Result<bool>.Success(!blocked.Value);
    }

    /// <summary>
    /// The adjacent cell one wants to reach from a longer move, so that a slow frame
    /// walks one cell instead of jumping: the sign of each axis, never more than one.
    /// </summary>
    public static WorldPosition OneStepTowards(WorldPosition from, long targetX, long targetY)
        => new(
            from.X + Direction(from.X, targetX),
            from.Y + Direction(from.Y, targetY));

    private static long Direction(long from, long target)
        => target > from ? 1 : target < from ? -1 : 0;

    private static Result<bool> Failure(string code, string message)
        => Result<bool>.Failure(new Error(code, message, ErrorSeverity.Error));
}
