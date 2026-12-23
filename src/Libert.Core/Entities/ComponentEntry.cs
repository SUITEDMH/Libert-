namespace Libert.Core.Entities;

/// <summary>
/// One stored component with the type it was stored under — the type the
/// codec registry is queried with when the store owner serializes a capture.
/// </summary>
public readonly record struct ComponentEntry(Type Type, object Value);
