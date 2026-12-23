namespace Libert.World;

/// <summary>
/// A point on the world map, in abstract world units. Conversions to tiles,
/// meters or pixels stay centralized and are introduced with the rendering
/// prototypes (ARCH-001 §10); nothing here assumes a screen.
/// </summary>
public readonly record struct WorldPosition(long X, long Y);
