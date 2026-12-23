namespace Libert.Core.Entities;

/// <summary>
/// Marker for component types. A type becomes a component by implementing this
/// interface. The entity store only stores components; the module that owns a
/// component type is the only one that creates, changes and interprets it.
/// </summary>
public interface IEntityComponent;
