using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.World;

/// <summary>The observable outcome of one player step.</summary>
public enum PlayerStepStatus
{
    Moved,
    Collision,
    StoneBlocked
}

/// <summary>
/// Applies one whole-cell player step through the world rules and owns the resulting
/// Location write. The Godot host supplies input and presentation; it does not need to
/// reproduce the collision, obstacle or persistence rules itself.
/// </summary>
public static class PlayerSteps
{
    public static Result<PlayerStepStatus> TryStep(
        EntityStore store,
        EntityId player,
        EntityId? stone,
        WorldPosition next)
    {
        ArgumentNullException.ThrowIfNull(store);

        var current = store.Get<Location>(player);
        if (current.IsFailure)
            return Result<PlayerStepStatus>.Failure(current.Error!);

        var allowed = Steps.IsAllowed(store, current.Value.Position, next);
        if (allowed.IsFailure)
            return Result<PlayerStepStatus>.Failure(allowed.Error!);
        if (!allowed.Value)
            return Result<PlayerStepStatus>.Success(PlayerStepStatus.Collision);

        var stoneBlocked = IsStoneBlocking(store, stone, next);
        if (stoneBlocked.IsFailure)
            return Result<PlayerStepStatus>.Failure(stoneBlocked.Error!);
        if (stoneBlocked.Value)
            return Result<PlayerStepStatus>.Success(PlayerStepStatus.StoneBlocked);

        var stored = store.Set(player, new Location(next));
        if (stored.IsFailure)
            return Result<PlayerStepStatus>.Failure(stored.Error!);

        return Result<PlayerStepStatus>.Success(PlayerStepStatus.Moved);
    }

    /// <summary>
    /// Reconciles a position returned by another view, such as the 3D room,
    /// without applying the one-cell rule of an ordinary step. The destination
    /// must still be walkable and free of a ground stone before the single
    /// Location write is made.
    /// </summary>
    public static Result<PlayerStepStatus> Reconcile(
        EntityStore store,
        EntityId player,
        EntityId? stone,
        WorldPosition destination)
    {
        ArgumentNullException.ThrowIfNull(store);

        var current = store.Get<Location>(player);
        if (current.IsFailure)
            return Result<PlayerStepStatus>.Failure(current.Error!);

        var free = Steps.IsCellFree(store, destination);
        if (free.IsFailure)
            return Result<PlayerStepStatus>.Failure(free.Error!);
        if (!free.Value)
            return Result<PlayerStepStatus>.Success(PlayerStepStatus.Collision);

        var stoneBlocked = IsStoneBlocking(store, stone, destination);
        if (stoneBlocked.IsFailure)
            return Result<PlayerStepStatus>.Failure(stoneBlocked.Error!);
        if (stoneBlocked.Value)
            return Result<PlayerStepStatus>.Success(PlayerStepStatus.StoneBlocked);

        var stored = store.Set(player, new Location(destination));
        if (stored.IsFailure)
            return Result<PlayerStepStatus>.Failure(stored.Error!);

        return Result<PlayerStepStatus>.Success(PlayerStepStatus.Moved);
    }

    private static Result<bool> IsStoneBlocking(
        EntityStore store,
        EntityId? stone,
        WorldPosition destination)
    {
        if (stone is not { } stoneId || !store.Contains(stoneId))
            return Result<bool>.Success(false);

        // A carried stone is not a ground obstacle, whatever entity carries it.
        // An unknown stone keeps the old behavior: it cannot block a step. A
        // known ground stone without a location is malformed, however, and must
        // be reported instead of silently becoming walkable.
        var carried = StoneInteractions.IsCarriedBy(store, stoneId);
        if (carried.IsFailure)
            return Result<bool>.Failure(carried.Error!);
        if (carried.Value)
            return Result<bool>.Success(false);

        var location = store.Get<Location>(stoneId);
        if (location.IsFailure)
            return Result<bool>.Failure(location.Error!);
        return Result<bool>.Success(location.Value.Position == destination);
    }
}
