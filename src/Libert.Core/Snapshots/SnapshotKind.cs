namespace Libert.Core.Snapshots;

/// <summary>Why a save was made. It is stored by name (ARCH-001 §12).</summary>
public enum SnapshotKind : byte
{
    /// <summary>Asked by the player. Never deleted automatically.</summary>
    Manual = 0,

    /// <summary>Made by the game, including before it stops. Only the latest ones are kept.</summary>
    Automatic = 1,

    /// <summary>Made before a decisive event. Never deleted automatically.</summary>
    Decisive = 2,

    /// <summary>A distinct, non-destructive player checkpoint.</summary>
    Checkpoint = 3
}
