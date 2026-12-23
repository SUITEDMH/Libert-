using Libert.Core.Entities;

namespace Libert.World;

/// <summary>Where an entity currently stands on the world map.</summary>
public readonly record struct Location(WorldPosition Position)
    : IEntityComponent;
