using Libert.Core.Results;

namespace Libert.World;

/// <summary>
/// The number of canonical world units represented by one local cell of a zone.
/// The scale is immutable and is created only when its value is valid.
/// </summary>
public sealed record ZoneScale
{
    private ZoneScale(decimal worldUnitsPerCell)
        => WorldUnitsPerCell = worldUnitsPerCell;

    public decimal WorldUnitsPerCell { get; }

    /// <summary>The legacy and identity projection: one cell is one world unit.</summary>
    public static ZoneScale Identity { get; } = new(1);

    /// <summary>Creates a scale, refusing zero and negative values.</summary>
    public static Result<ZoneScale> Create(decimal worldUnitsPerCell)
    {
        // Decimal is finite by construction, so positivity is the only value
        // rule that can fail at this API boundary.
        if (worldUnitsPerCell <= 0)
        {
            return Result<ZoneScale>.Failure(new Error(
                "world.invalid_scale",
                "A zone scale must be strictly positive and finite.",
                ErrorSeverity.Error));
        }

        return Result<ZoneScale>.Success(new ZoneScale(worldUnitsPerCell));
    }
}
