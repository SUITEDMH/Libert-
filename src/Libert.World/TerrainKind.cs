namespace Libert.World;

/// <summary>
/// What a zone is made of. Descriptive on purpose: it says what the ground looks
/// like, not what one may do on it. A lake is water and blocks movement, a river can
/// be water and walkable, and the collision flag stays the one deciding that.
/// </summary>
public enum TerrainKind : byte
{
    /// <summary>Open ground: the default, and what zones saved before this read as.</summary>
    Plain = 0,

    /// <summary>Trees and undergrowth.</summary>
    Forest = 1,

    /// <summary>A stretch of water.</summary>
    Water = 2,

    /// <summary>Bare rock.</summary>
    Rock = 3,

    /// <summary>A lived-in place: the camp, a village floor.</summary>
    Camp = 4
}
