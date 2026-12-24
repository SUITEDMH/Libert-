using Libert.Core.Entities;
using Libert.World;

namespace Libert.AI;

/// <summary>
/// The wandering state of a non-player character: the point it walks next,
/// how many world units it covers per simulated second, and the distance
/// earned but not yet walked when a session step is shorter than a second.
/// Only entities carrying this component are moved by <see cref="WanderSystem"/>;
/// the player character never has one. On arrival the target is redrawn
/// anywhere inside the deepest zone containing the character, so a walker
/// stays on the map without any content to go to yet.
/// </summary>
public readonly record struct Walker(
    WorldPosition Target,
    long SpeedPerSecond,
    long CarryUnitTicks) : IEntityComponent
{
    /// <summary>
    /// Fastest speed the rules accept. The codec refuses anything above it,
    /// which keeps the per-run arithmetic far from the range of a long.
    /// </summary>
    public const long MaxSpeedPerSecond = 1_000_000;
}
