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
/// player's effective whole-cell position; <see cref="CarriedBy"/> is the
/// persistent source of truth for who carries the stone.
/// </summary>
public static class StoneInteractions
{
    /// <summary>Picks up a stone within the inclusive Chebyshev reach.</summary>
    /// <returns><see cref="StoneInteractionStatus.OutOfReach"/> without a write
    /// when the stone is too far away.</returns>
    public static Result<StoneInteractionStatus> TryPickUp(
        EntityStore store,
        EntityId player,
        EntityId stone,
        WorldPosition playerPosition,
        long reachCells)
    {
        ArgumentNullException.ThrowIfNull(store);

        var pairError = ValidatePair(store, player, stone);
        if (pairError is not null)
            return Result<StoneInteractionStatus>.Failure(pairError);

        var current = store.Get<Location>(stone);
        if (current.IsFailure)
            return Result<StoneInteractionStatus>.Failure(current.Error!);

        var carried = CarriedByOrNull(store, stone);
        if (carried.IsFailure)
            return Result<StoneInteractionStatus>.Failure(carried.Error!);

        if (carried.Value is { } existing)
        {
            if (existing.Carrier != player)
                return Result<StoneInteractionStatus>.Failure(new Error(
                    "world.stone_already_carried",
                    "Another entity is already carrying this stone.",
                    ErrorSeverity.Error));

            // Picking up is only the ground-to-hand transition. A repeated pick
            // up is idempotent; FollowPlayer, not this gesture, synchronizes the
            // stone after the carrier moves.
            return Result<StoneInteractionStatus>.Success(
                StoneInteractionStatus.PickedUp);
        }

        if (!Interest.IsNear(playerPosition, current.Value.Position, reachCells))
            return Result<StoneInteractionStatus>.Success(
                StoneInteractionStatus.OutOfReach);

        var placed = PlaceAt(store, stone, playerPosition,
            StoneInteractionStatus.PickedUp);
        if (placed.IsFailure)
            return placed;

        var marked = store.Set(stone, new CarriedBy(player));
        if (marked.IsFailure)
        {
            // The store has already validated both entities and components;
            // this is only a defensive rollback for an unexpected refusal.
            _ = store.Set(stone, current.Value);
            return Result<StoneInteractionStatus>.Failure(marked.Error!);
        }

        return Result<StoneInteractionStatus>.Success(
            StoneInteractionStatus.PickedUp);
    }

    /// <summary>Drops a stone carried by <paramref name="player"/> at the
    /// player's effective position.</summary>
    public static Result<StoneInteractionStatus> TryDrop(
        EntityStore store,
        EntityId player,
        EntityId stone,
        WorldPosition playerPosition)
    {
        ArgumentNullException.ThrowIfNull(store);

        var pairError = ValidatePair(store, player, stone);
        if (pairError is not null)
            return Result<StoneInteractionStatus>.Failure(pairError);

        var carried = CarriedByOrNull(store, stone);
        if (carried.IsFailure)
            return Result<StoneInteractionStatus>.Failure(carried.Error!);
        if (carried.Value is not { } existing || existing.Carrier != player)
            return Result<StoneInteractionStatus>.Success(
                StoneInteractionStatus.NotCarried);

        var current = store.Get<Location>(stone);
        if (current.IsFailure)
            return Result<StoneInteractionStatus>.Failure(current.Error!);

        var placed = PlaceAt(store, stone, playerPosition,
            StoneInteractionStatus.Dropped);
        if (placed.IsFailure)
            return placed;

        var removed = store.RemoveComponent<CarriedBy>(stone);
        if (removed.IsFailure)
        {
            _ = store.Set(stone, current.Value);
            return Result<StoneInteractionStatus>.Failure(removed.Error!);
        }

        return Result<StoneInteractionStatus>.Success(
            StoneInteractionStatus.Dropped);
    }

    /// <summary>
    /// Keeps a stone at its carrier's effective position and returns the
    /// stone's resulting position for both views. A stone on the ground, or
    /// carried by another entity, is not moved by this player.
    /// </summary>
    public static Result<WorldPosition> FollowPlayer(
        EntityStore store,
        EntityId player,
        EntityId stone,
        WorldPosition playerPosition)
    {
        ArgumentNullException.ThrowIfNull(store);

        var pairError = ValidatePair(store, player, stone);
        if (pairError is not null)
            return Result<WorldPosition>.Failure(pairError);

        var current = store.Get<Location>(stone);
        if (current.IsFailure)
            return Result<WorldPosition>.Failure(current.Error!);

        var carried = CarriedByOrNull(store, stone);
        if (carried.IsFailure)
            return Result<WorldPosition>.Failure(carried.Error!);
        if (carried.Value is not { } existing || existing.Carrier != player)
            return Result<WorldPosition>.Success(current.Value.Position);

        if (current.Value.Position != playerPosition)
        {
            var stored = store.Set(stone, new Location(playerPosition));
            if (stored.IsFailure)
                return Result<WorldPosition>.Failure(stored.Error!);
        }

        return Result<WorldPosition>.Success(playerPosition);
    }

    /// <summary>
    /// Reads whether a stone is carried, optionally restricted to one carrier.
    /// A missing component, or a carrier no longer present in the store, is a
    /// normal ground state, including for legacy saves and removed carriers.
    /// </summary>
    public static Result<bool> IsCarriedBy(
        EntityStore store,
        EntityId stone,
        EntityId? carrier = null)
    {
        ArgumentNullException.ThrowIfNull(store);

        var carried = CarriedByOrNull(store, stone);
        if (carried.IsFailure)
            return Result<bool>.Failure(carried.Error!);
        return Result<bool>.Success(carried.Value is { } existing
            && (carrier is null || existing.Carrier == carrier));
    }

    private static Result<CarriedBy?> CarriedByOrNull(
        EntityStore store,
        EntityId stone)
    {
        var carried = store.Get<CarriedBy>(stone);
        if (carried.IsFailure)
        {
            if (carried.Error?.Code == "entity.component_missing")
                return Result<CarriedBy?>.Success(null);
            return Result<CarriedBy?>.Failure(carried.Error!);
        }

        // A carrier that no longer exists cannot hold the stone. Treat the
        // component like the legacy absent-component ground state; a later
        // pick up replaces it with the real carrier.
        return store.Contains(carried.Value.Carrier)
            ? Result<CarriedBy?>.Success(carried.Value)
            : Result<CarriedBy?>.Success(null);
    }

    private static Error? ValidatePair(
        EntityStore store,
        EntityId player,
        EntityId stone)
    {
        if (player == stone)
            return new Error("world.stone_invalid_interaction",
                "A stone cannot be carried by itself.", ErrorSeverity.Error);
        if (!store.Contains(player) || !store.Contains(stone))
            return new Error("entity.unknown",
                "Both the carrier and the stone must exist in the store.",
                ErrorSeverity.Error);
        return null;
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
