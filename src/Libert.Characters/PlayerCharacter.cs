using Libert.Core.Entities;

namespace Libert.Characters;

/// <summary>
/// Marks the character controlled by the local player. The entity id is the
/// stable identity; the character name remains a display label and may be shared.
/// </summary>
public readonly record struct PlayerCharacter : IEntityComponent;
