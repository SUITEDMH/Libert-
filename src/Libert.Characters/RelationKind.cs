namespace Libert.Characters;

/// <summary>
/// Nature of a directed link between two characters. The first version keeps
/// the basic social fabric; richer kinds become content definitions later.
/// </summary>
public enum RelationKind : byte
{
    Acquaintance = 0,
    Friend = 1,
    Enemy = 2,
}
