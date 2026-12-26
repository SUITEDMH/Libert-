using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.World;

/// <summary>The observable outcome of one stone interaction.</summary>
public enum StoneInteractionStatus
{
    PickedUp,
    Dropped,
    OutOfReach,
    NotCarried
}

/// <summary>
/// Applies the stone gestures through the world store. Godot supplies the
/// player's effective whole-cell position and the provisional carried flag;
/// the stone's persistent <see cref="Location"/> stays in the engine.
/// </summary>
public static class StoneInteractions
{
    /// <summary>Picks up a stone within the inclusive Chebyshev reach.</summary>
    /// <returns><see cref="StoneInteractionStatus.OutOfReach"/> without a write
    /// when the stone is too far away.</returns>
    public static Result<StoneInteractionStatus> TryPickUp(
        EntityStore store,
        EntityId stone,
        WorldPosition playerPosition,
        long reachCells)
    {
        ArgumentNullException.ThrowIfNull(store);

        var current = store.Get<Location>(stone);
        if (current.IsFailure)
            return Result<StoneInteractionStatus>.Failure(current.Error!);

        if (!Interest.IsNear(playerPosition, current.Value.Position, reachCells))
            return Result<StoneInteractionStatus>.Success(
                StoneInteractionStatus.OutOfReach);

        return PlaceAt(store, stone, playerPosition,
            StoneInteractionStatus.PickedUp);
    }

    /// <summary>Drops a carried stone at the player's effective position.</summary>
    public static Result<StoneInteractionStatus> TryDrop(
        EntityStore store,
        EntityId stone,
        WorldPosition playerPosition,
        bool stoneCarried)
    {
        ArgumentNullException.ThrowIfNull(store);

        if (!stoneCarried)
            return Result<StoneInteractionStatus>.Success(
                StoneInteractionStatus.NotCarried);

        var current = store.Get<Location>(stone);
        if (current.IsFailure)
            return Result<StoneInteractionStatus>.Failure(current.Error!);

        return PlaceAt(store, stone, playerPosition,
            StoneInteractionStatus.Dropped);
    }

    /// <summary>
    /// Keeps a carried stone at the player's effective position and returns the
    /// stone's resulting position for both views. A stone on the ground is not
    /// moved and its current position is returned without a write.
    /// </summary>
    public static Result<WorldPosition> FollowPlayer(
        EntityStore store,
        EntityId stone,
        WorldPosition playerPosition,
        bool stoneCarried)
    {
        ArgumentNullException.ThrowIfNull(store);

        var current = store.Get<Location>(stone);
        if (current.IsFailure)
            return Result<WorldPosition>.Failure(current.Error!);
        if (!stoneCarried)
            return Result<WorldPosition>.Success(current.Value.Position);

        if (current.Value.Position != playerPosition)
        {
            var stored = store.Set(stone, new Location(playerPosition));
            if (stored.IsFailure)
                return Result<WorldPosition>.Failure(stored.Error!);
        }

        return Result<WorldPosition>.Success(playerPosition);
    }

    private static Result<StoneInteractionStatus> PlaceAt(
        EntityStore store,
        EntityId stone,
        WorldPosition position,
        StoneInteractionStatus status)
    {
        var stored = store.Set(stone, new Location(position));
        return stored.IsFailure
            ? Result<StoneInteractionStatus>.Failure(stored.Error!)
            : Result<StoneInteractionStatus>.Success(status);
    }
}
