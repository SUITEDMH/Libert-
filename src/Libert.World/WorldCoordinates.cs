using Libert.Core.Results;

namespace Libert.World;

/// <summary>
/// Exact conversions between local cell coordinates and canonical world
/// coordinates. No rounding is performed: a value that cannot be represented
/// exactly is refused instead of being silently changed.
/// </summary>
public static class WorldCoordinates
{
    /// <summary>Projects a local position into canonical world units.</summary>
    public static Result<WorldPosition> ToWorld(
        ScalePosition position, ZoneScale scale)
    {
        ArgumentNullException.ThrowIfNull(scale);

        var factor = ExactRational.FromDecimal(scale.WorldUnitsPerCell);
        var x = ExactRational.FromDecimal(position.X).Multiply(factor).ToInt64();
        if (x.IsFailure)
            return Result<WorldPosition>.Failure(x.Error!);
        var y = ExactRational.FromDecimal(position.Y).Multiply(factor).ToInt64();
        if (y.IsFailure)
            return Result<WorldPosition>.Failure(y.Error!);

        return Result<WorldPosition>.Success(new WorldPosition(x.Value, y.Value));
    }

    /// <summary>Projects a canonical world position into local cell coordinates.</summary>
    public static Result<ScalePosition> FromWorld(
        WorldPosition position, ZoneScale scale)
    {
        ArgumentNullException.ThrowIfNull(scale);

        var factor = ExactRational.FromDecimal(scale.WorldUnitsPerCell);
        var x = ExactRational.FromInt64(position.X).Divide(factor).ToDecimal();
        if (x.IsFailure)
            return Result<ScalePosition>.Failure(x.Error!);
        var y = ExactRational.FromInt64(position.Y).Divide(factor).ToDecimal();
        if (y.IsFailure)
            return Result<ScalePosition>.Failure(y.Error!);

        var local = new ScalePosition(x.Value, y.Value);

        // Verify the complete projection, not just each decimal independently.
        // This protects the contract if the conversion implementation changes.
        var roundTrip = ToWorld(local, scale);
        if (roundTrip.IsFailure)
            return Result<ScalePosition>.Failure(roundTrip.Error!);
        if (roundTrip.Value != position)
        {
            return Result<ScalePosition>.Failure(new Error(
                "world.coordinate_not_representable",
                "The local projection cannot round-trip without loss.",
                ErrorSeverity.Error));
        }

        return Result<ScalePosition>.Success(local);
    }
}
