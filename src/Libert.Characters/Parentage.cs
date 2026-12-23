using System.Collections.Immutable;
using Libert.Core.Entities;

namespace Libert.Characters;

/// <summary>
/// Parents of one child, in insertion order: the child carries its parentage,
/// so the canonical lineage question ("who are my parents") reads one
/// component. Immutable, like the other character components: the service
/// replaces the whole value, keeping captures consistent.
/// </summary>
public sealed record Parentage(ImmutableArray<ParentLink> Links)
    : IEntityComponent;
