namespace Libert.World;

/// <summary>
/// Axis-aligned rectangular bounds of a zone. Edges are inclusive for
/// containment, but two zones only overlap when their interiors intersect:
/// zones may share a border without overlapping.
/// </summary>
public readonly record struct ZoneBounds(
    long MinX, long MinY, long MaxX, long MaxY)
{
    public bool IsValid => MinX <= MaxX && MinY <= MaxY;

    public bool Contains(WorldPosition position)
        => position.X >= MinX && position.X <= MaxX
        && position.Y >= MinY && position.Y <= MaxY;

    /// <summary>Interior intersection: shared edges and corners do not count.</summary>
    public bool Overlaps(ZoneBounds other)
        => MinX < other.MaxX && other.MinX < MaxX
        && MinY < other.MaxY && other.MinY < MaxY;
}
