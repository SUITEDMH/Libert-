namespace Libert.Persistence.Snapshots;

/// <summary>Why a save was made. It is stored by name (ARCH-001 §12).</summary>
public enum SnapshotKind : byte
{
    /// <summary>Asked by the player. Never deleted by the store.</summary>
    Manual = 0,

    /// <summary>Made by the game, including before it stops. Only the latest ones are kept.</summary>
    Automatic = 1,

    /// <summary>Made before a decisive event. Never deleted by the store.</summary>
    Decisive = 2
}
