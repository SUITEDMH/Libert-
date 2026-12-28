namespace Libert.World;

/// <summary>
/// A position in the local cell coordinates of a zone. Decimal coordinates
/// allow an exact fractional projection; conversion back to world units is
/// validated by <see cref="WorldCoordinates"/>.
/// </summary>
public readonly record struct ScalePosition(decimal X, decimal Y);
