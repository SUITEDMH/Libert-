using Libert.Core.Entities;
using Libert.Core.Identity;

namespace Libert.World;

/// <summary>
/// The entity carrying an object. The component is present only while the object
/// is carried; removing it puts the object back on the ground.
/// </summary>
public readonly record struct CarriedBy(EntityId Carrier) : IEntityComponent;
