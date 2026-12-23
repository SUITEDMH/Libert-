using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Core.Entities;

/// <summary>
/// Untyped view of a codec, used by the owner of the entity store to
/// serialize components whose static type is only known at run time.
/// </summary>
public interface IComponentCodecEntry
{
    ContentId Key { get; }

    Type ComponentType { get; }

    string Write(object component);

    Result<object> Read(string json);
}
