using Libert.Core.Identity;

namespace Libert.Characters;

/// <summary>One parent of a child, with the nature of the link.</summary>
public readonly record struct ParentLink(EntityId Parent, ParentKind Kind);
