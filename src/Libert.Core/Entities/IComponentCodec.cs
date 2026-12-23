using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Core.Entities;

/// <summary>
/// Serialization contract for one component type. The module that owns the
/// component type also owns its codec: it names the stable key stored in
/// saves, writes the component as JSON and reads it back strictly. The key
/// never changes meaning; a shape change requires a new key or a reader that
/// refuses the old one explicitly.
/// </summary>
public interface IComponentCodec<TComponent> where TComponent : IEntityComponent
{
    ContentId Key { get; }

    string Write(TComponent component);

    Result<TComponent> Read(string json);
}
