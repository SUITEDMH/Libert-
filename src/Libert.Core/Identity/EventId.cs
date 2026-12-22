namespace Libert.Core.Identity;

public readonly record struct EventId(Guid Value)
{
    public static EventId New() => new(Guid.NewGuid());
    public bool IsEmpty => Value == Guid.Empty;
}
