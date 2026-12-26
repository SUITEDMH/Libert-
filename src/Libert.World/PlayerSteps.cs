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

        if (stone is { } stoneId && store.Contains(stoneId))
        {
            // A carried stone is not a ground obstacle, whatever entity carries
            // it. An unknown stone keeps the old behavior: it cannot block a step.
            var carried = StoneInteractions.IsCarriedBy(store, stoneId);
            if (carried.IsFailure)
                return Result<PlayerStepStatus>.Failure(carried.Error!);
            if (!carried.Value)
            {
                var stoneLocation = store.Get<Location>(stoneId);
                if (stoneLocation.IsSuccess && stoneLocation.Value.Position == next)
                    return Result<PlayerStepStatus>.Success(PlayerStepStatus.StoneBlocked);
            }
        }

        var stored = store.Set(player, new Location(next));
        if (stored.IsFailure)
            return Result<PlayerStepStatus>.Failure(stored.Error!);

        return Result<PlayerStepStatus>.Success(PlayerStepStatus.Moved);
    }
}
