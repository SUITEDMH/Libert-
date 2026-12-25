using Godot;
using Libert.Composition;
using Libert.Persistence.Sqlite;
using Libert.Simulation.Sessions;

namespace Libert.Host;

/// <summary>
/// The saves of the host: one database in the user folder, opened once at startup,
/// fed by the session's own cadence, and closed by a save when the window closes.
/// </summary>
/// <remarks>
/// Nothing here decides what is saved or when: the session does that, through
/// <see cref="SessionSaveOptions"/>. The host only says where the file lives and
/// what to do when the database refuses to open, which must never stop the game.
/// </remarks>
public partial class Main
{
    /// <summary>How many automatic saves are kept before the oldest ones go.</summary>
    private const int SavesToKeep = 5;

    /// <summary>Playing time between two automatic saves.</summary>
    private static readonly TimeSpan AutomaticSaveEvery = TimeSpan.FromSeconds(20);

    /// <summary>Version written into every save (ARCH-001 §12).</summary>
    private const string SaveGameVersion = "0.1.0-prototype";

    private SqliteSessionSnapshotStore? _saves;
    private SqliteSessionCaptureWriter? _writer;
    private bool _closing;

    private static string SavesPath
        => ProjectSettings.GlobalizePath("user://saves/session.db");

    /// <summary>
    /// Opens the database, or gives up on saving for this run. A game that cannot
    /// save is still a game: it says so once and plays on.
    /// </summary>
    private async Task OpenSavesAsync()
    {
        if (_noSaves)
        {
            Log("sauvegardes : désactivées par --no-saves");
            return;
        }

        var store = new SqliteSessionSnapshotStore(SavesPath, SavesToKeep);
        var opened = await store.InitializeAsync();
        if (opened.IsFailure)
        {
            Log($"sauvegardes : ouverture impossible ({opened.Error?.Code}),"
                + " le jeu continue sans");
            await store.DisposeAsync();
            return;
        }

        _saves = store;
        _writer = new SqliteSessionCaptureWriter(store, gameVersion: SaveGameVersion);

        var existing = await store.ListAsync();
        Log(existing.IsSuccess
            ? $"sauvegardes : {SavesPath} ouvert, {existing.Value.Count} sauvegarde(s) déjà là"
            : $"sauvegardes : ouvert, liste illisible ({existing.Error?.Code})");
    }

    /// <summary>What the session needs to save by itself, or null when it cannot.</summary>
    private SessionSaveOptions? SaveOptions()
        => _writer is null
            ? null
            : new SessionSaveOptions(_writer, AutomaticSaveEvery);

    /// <summary>
    /// The window is closing: save, then leave. A refused save is written into the
    /// log with its reason instead of being swallowed, and the game still closes:
    /// a player who asked to quit must not be trapped by a full disk.
    /// </summary>
    private async Task SaveAndQuitAsync()
    {
        if (_closing)
            return;
        _closing = true;

        if (_session is { } session)
        {
            var saved = await session.SaveAndStopAsync();
            Log(saved.IsSuccess
                ? "sauvegardes : fermeture enregistrée"
                : $"sauvegardes : fermeture refusée ({saved.Error?.Code} - "
                    + $"{saved.Error?.Message}), la partie n'est pas enregistrée");
        }

        await CloseSavesAsync();
        GetTree().Quit();
    }

    private async Task CloseSavesAsync()
    {
        if (_saves is null)
            return;

        var store = _saves;
        _saves = null;
        _writer = null;
        await store.DisposeAsync();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMCloseRequest)
            _ = SaveAndQuitAsync();
    }
}
