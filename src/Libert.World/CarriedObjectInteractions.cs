using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.World;

/// <summary>The observable result of one carried-object gesture.</summary>
public enum CarriedObjectInteractionStatus : byte
{
    PickedUp,
    Dropped,
    OutOfReach
}

/// <summary>
/// Generic carried-object transport built on the persistent <see
/// cref="Location"/> and <see cref="CarriedBy"/> components. The actor picks up
/// a nearby object, or puts down the object they already carry. A missing
/// carrier component is the legacy ground state; a carrier that no longer
/// exists is treated the same way, as in the original stone interaction.
///
/// The stone interaction implementation is deliberately reused as the
/// component-level transaction primitive: it does not inspect the object's
/// content definition and therefore also works for any other located entity.
/// Call <see cref="FollowCarrier"/> after the carrier moves to keep the object
/// at the carrier's effective position.
/// </summary>
public static class CarriedObjectInteractions
{
    public static Result<CarriedObjectInteractionStatus> TryInteract(
        EntityStore store,
        EntityId actor,
        EntityId target,
        long reachCells)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (reachCells < 0)
            return Failure<CarriedObjectInteractionStatus>("world.carried_object_invalid_reach",
                "The interaction reach cannot be negative.");
        if (ValidatePair(store, actor, target) is { } pairError)
            return Result<CarriedObjectInteractionStatus>.Failure(pairError);

        var actorLocation = store.Get<Location>(actor);
        if (actorLocation.IsFailure)
            return Result<CarriedObjectInteractionStatus>.Failure(actorLocation.Error!);
        var targetLocation = store.Get<Location>(target);
        if (targetLocation.IsFailure)
            return Result<CarriedObjectInteractionStatus>.Failure(targetLocation.Error!);

        var carried = store.Get<CarriedBy>(target);
        CarriedBy? currentCarrier = null;
        if (carried.IsSuccess)
        {
            if (store.Contains(carried.Value.Carrier))
                currentCarrier = carried.Value;
        }
        else if (carried.Error?.Code != "entity.component_missing")
        {
            return Result<CarriedObjectInteractionStatus>.Failure(carried.Error!);
        }

        if (currentCarrier is { } existing && existing.Carrier == actor)
        {
            return Map(StoneInteractions.TryDrop(
                store, actor, target, actorLocation.Value.Position));
        }
        if (currentCarrier is not null)
        {
            return Result<CarriedObjectInteractionStatus>.Failure(new Error(
                "world.carried_object_already_carried",
                "Another entity is already carrying this object.",
                ErrorSeverity.Error));
        }

        if (!Interest.IsNear(actorLocation.Value.Position,
                targetLocation.Value.Position, reachCells))
        {
            return Result<CarriedObjectInteractionStatus>.Success(
                CarriedObjectInteractionStatus.OutOfReach);
        }

        return Map(StoneInteractions.TryPickUp(
            store, actor, target, actorLocation.Value.Position, reachCells));
    }

    /// <summary>
    /// Keeps a carried object at its carrier's position. Objects on the ground,
    /// or carried by another entity, are not moved by this call.
    /// </summary>
    public static Result<WorldPosition> FollowCarrier(
        EntityStore store,
        EntityId carrier,
        EntityId target)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (ValidatePair(store, carrier, target) is { } pairError)
            return Result<WorldPosition>.Failure(pairError);
        var carrierLocation = store.Get<Location>(carrier);
        if (carrierLocation.IsFailure)
            return Result<WorldPosition>.Failure(carrierLocation.Error!);
        return StoneInteractions.FollowPlayer(store, carrier, target,
            carrierLocation.Value.Position);
    }

    private static Error? ValidatePair(
        EntityStore store,
        EntityId actor,
        EntityId target)
    {
        if (actor == target)
            return new Error("world.carried_object_invalid_interaction",
                "An object cannot be carried by itself.", ErrorSeverity.Error);
        if (!store.Contains(actor) || !store.Contains(target))
            return new Error("entity.unknown",
                "Both the carrier and the object must exist in the store.",
                ErrorSeverity.Error);
        return null;
    }

    private static Result<CarriedObjectInteractionStatus> Map(
        Result<StoneInteractionStatus> result)
    {
        if (result.IsFailure)
            return Result<CarriedObjectInteractionStatus>.Failure(result.Error!);
        return result.Value switch
        {
            StoneInteractionStatus.PickedUp =>
                Result<CarriedObjectInteractionStatus>.Success(
                    CarriedObjectInteractionStatus.PickedUp),
            StoneInteractionStatus.Dropped =>
                Result<CarriedObjectInteractionStatus>.Success(
                    CarriedObjectInteractionStatus.Dropped),
            StoneInteractionStatus.OutOfReach =>
                Result<CarriedObjectInteractionStatus>.Success(
                    CarriedObjectInteractionStatus.OutOfReach),
            _ => Result<CarriedObjectInteractionStatus>.Failure(new Error(
                "world.carried_object_not_carried",
                "The object is not carried by this actor.", ErrorSeverity.Error))
        };
    }

    private static Result<T> Failure<T>(string code, string message)
        => Result<T>.Failure(new Error(code, message, ErrorSeverity.Error));
}
