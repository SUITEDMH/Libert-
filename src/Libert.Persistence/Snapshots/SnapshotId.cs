namespace Libert.Persistence.Snapshots;

/// <summary>Identifies one save. A session can have several.</summary>
public readonly record struct SnapshotId(Guid Value)
{
    public static SnapshotId New() => new(Guid.NewGuid());
    public bool IsEmpty => Value == Guid.Empty;
}
