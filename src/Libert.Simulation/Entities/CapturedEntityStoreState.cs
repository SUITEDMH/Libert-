using Libert.Core.Entities;

namespace Libert.Simulation.Entities;

/// <summary>
/// A decoded entity-store capture. The JSON is owned by <see cref="EntityStoreSystem"/>;
/// this type lets a composition-level service select a subset without decoding it a second time.
/// </summary>
public sealed record CapturedEntityStoreState(
    IReadOnlyList<CapturedEntityState> Entities);

/// <summary>One entity and its decoded components, in capture order.</summary>
public sealed record CapturedEntityState(
    EntityInfo Info,
    IReadOnlyList<CapturedComponentState> Components);

/// <summary>One decoded component and the codec that produced it.</summary>
public sealed record CapturedComponentState(
    IComponentCodecEntry Codec,
    object Value);
