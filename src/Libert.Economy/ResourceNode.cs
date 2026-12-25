using Libert.Core.Entities;
using Libert.Core.Identity;

namespace Libert.Economy;

/// <summary>
/// Something to gather, standing somewhere: a berry bush, a flint outcrop, a dead
/// tree. The item it yields comes from the content document, so a new era can offer
/// new resources without touching the code; the quantity is what is left.
/// </summary>
/// <remarks>
/// A node is an ordinary entity with a position, like the stone of the camp, which is
/// what makes it visible, captured and restored with everything else. It is not a
/// stock: a stock belongs to a character, a node belongs to the ground.
/// </remarks>
public sealed record ResourceNode(ContentId Item, int Quantity) : IEntityComponent
{
    /// <summary>The largest quantity a node may carry, so a typo cannot create a well.</summary>
    public const int MaxQuantity = 1000;
}
