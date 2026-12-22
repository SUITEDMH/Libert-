namespace Libert.Core.Identity;

public readonly record struct EntityId(Guid Value)
{
    public static EntityId New() => new(Guid.NewGuid());
    public bool IsEmpty => Value == Guid.Empty;
}
