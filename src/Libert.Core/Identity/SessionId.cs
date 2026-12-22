namespace Libert.Core.Identity;

public readonly record struct SessionId(Guid Value)
{
    public static SessionId New() => new(Guid.NewGuid());
    public bool IsEmpty => Value == Guid.Empty;
}
