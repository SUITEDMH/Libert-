using Libert.Core.Entities;
using Libert.Core.Time;

namespace Libert.Characters;

/// <summary>
/// Identity of a character entity: the name they are known by and the instant
/// they were born. Owned by the Characters module; other modules read it
/// through contracts.
/// </summary>
public sealed record CharacterIdentity(string Name, SimulationInstant BornAt)
    : IEntityComponent;
