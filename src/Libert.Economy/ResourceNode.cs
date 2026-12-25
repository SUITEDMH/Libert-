using Libert.Core.Entities;
using Libert.Core.Identity;

namespace Libert.Economy;

/// <summary>
/// Something to gather, standing somewhere: a berry bush, a flint outcrop, a dead
/// tree. The item it yields comes from the content document, so a new era can offer
/// new resources without touching the code; <paramref name="Quantity"/> is what is
/// left, <paramref name="Capacity"/> what it can hold again over time.
/// </summary>
/// <remarks>
/// A node is an ordinary entity with a position, like the stone of the camp, which is
/// what makes it visible, captured and restored with everything else. It is not a
/// stock: a stock belongs to a character, a node belongs to the ground.
///
/// A node picked clean is removed from the store, so it never regrows: the ground
/// stays bare where it was emptied. Only a node left with something can fill up
/// again, up to its capacity.
/// </remarks>
public sealed record ResourceNode(ContentId Item, int Quantity, int Capacity = 0)
    : IEntityComponent
{
    /// <summary>The largest quantity a node may carry, so a typo cannot create a well.</summary>
    public const int MaxQuantity = 1000;

    /// <summary>What it can hold at most: its capacity, or what it carries when unknown.</summary>
    public int FullCapacity => Capacity > 0 ? Capacity : Quantity;

    /// <summary>True when nothing can be added: a full node is left alone.</summary>
    public bool IsFull => Quantity >= FullCapacity;
}
