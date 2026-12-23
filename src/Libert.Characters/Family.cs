using Libert.Core.Entities;

namespace Libert.Characters;

/// <summary>
/// Marks an entity as a family: a named group that characters can belong to.
/// A family is a plain entity of the store, so it is created, captured and
/// restored exactly like any other entity.
/// </summary>
public sealed record Family(string Name) : IEntityComponent;
