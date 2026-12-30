namespace Libert.Composition;

/// <summary>
/// Projection state of one resource node during dynamic-region streaming.
/// These states are diagnostics and admission information; they are not persisted
/// as an additional component and do not change the resource's economy state.
/// Pending states preview the next atomic plan; they do not prove that a worker
/// or a commit is currently running.
/// </summary>
public enum ResourceNodeProjectionState
{
    /// <summary>Absent from both the active projection and the complete archive.</summary>
    Missing = 0,

    /// <summary>Loaded in the active projection and selected by the current plan.</summary>
    Active = 1,

    /// <summary>Retained only in the complete archive and not selected by the current plan.</summary>
    Archived = 2,

    /// <summary>Archived but selected for loading by the next atomic projection.</summary>
    PendingLoad = 3,

    /// <summary>Loaded but no longer selected; it remains active until the atomic unload.</summary>
    PendingUnload = 4,
}
