using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Persistence.Snapshots;
using Libert.Persistence.Sqlite;

namespace Libert.Host;

/// <summary>
/// Host use case for reading and renaming player save metadata. The store keeps
/// ownership of exact-row, transaction and SQLite rules; the host only exposes
/// the operations needed by the save history panel.
/// </summary>
internal sealed class HostSaveHistory
{
    private readonly SqliteSessionSnapshotStore _store;

    public HostSaveHistory(SqliteSessionSnapshotStore store)
        => _store = store ?? throw new ArgumentNullException(nameof(store));

    public ValueTask<Result<IReadOnlyList<SnapshotInfo>>> ListAsync(
        SaveSlotId slotId,
        CancellationToken cancellationToken = default)
        => _store.ListAsync(null, slotId, cancellationToken);

    public ValueTask<Result> RenameAsync(
        SnapshotId snapshotId,
        SaveSlotId slotId,
        string name,
        CancellationToken cancellationToken = default)
        => _store.RenameAsync(snapshotId, slotId, name, cancellationToken);
}
