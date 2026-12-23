using Libert.Core.Identity;

namespace Libert.Core.Entities;

/// <summary>
/// Readable metadata of one entity: its stable id and the content definition
/// it references, if any. The definition link is what a future content-version
/// save will list.
/// </summary>
public readonly record struct EntityInfo(
    EntityId Id,
    ContentId? DefinitionId,
    int DefinitionVersion);
