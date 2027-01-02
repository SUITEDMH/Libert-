using Godot;
using Libert.Composition;
using Libert.Content;
using Libert.Core.Snapshots;
using Libert.Persistence.Snapshots;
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
/// which slot it uses and what to do when the database refuses to open,
/// which must never stop the game.
/// </remarks>
public partial class Main
{
    /// <summary>How many automatic saves are kept before the oldest ones go.</summary>
    private const int SavesToKeep = 5;

    /// <summary>Playing time between two automatic saves.</summary>
    private static readonly TimeSpan AutomaticSaveEvery = TimeSpan.FromSeconds(20);

    /// <summary>Version written into every save (ARCH-001 §12).</summary>
    private const string SaveGameVersion = SqliteSessionCaptureWriter.ProductionGameVersion;

    private SqliteSessionSnapshotStore? _saves;
    private HostSaveHistory? _saveHistory;
    private ResumeDecision? _resume;
    private SqliteSessionCaptureWriter? _writer;
    private HostSessionCaptureWriter? _sessionWriter;
    private bool _closing;
    private bool _manualSavePending;
    private DateTimeOffset? _lastSaveAtUtc;

    /// <summary>Explicit recovery source supplied on the command line; never inferred.</summary>
    private string? _recoveryBackupArgument;
    private string? _savesUnavailableWarning;
    private string? _reportedRecoveryBackupWarning;

    private string? RecoveryBackupPath => _recoveryBackupArgument is null
        ? null
        : ProjectSettings.GlobalizePath(_recoveryBackupArgument);

    private string SavesPath
        => ProjectSettings.GlobalizePath(_worldSwitchTest
            ? "user://test/world-switch-test.db"
            : _checkpointTest
                ? "user://test/checkpoint-test.db"
                : _namedSavesTest
                    ? "user://test/named-saves-test.db"
                    : _testamentTest
                        ? "user://test/testament-test.db"
                        : "user://saves/session.db");

    /// <summary>
    /// Opens the database, or gives up on saving for this run. A game that cannot
    /// save is still a game: it says so once and plays on.
    /// </summary>
    private async Task OpenSavesAsync()
    {
        if (_slotsTest)
        {
            Log("sauvegardes : hook slots isolé, base du joueur non ouverte");
            return;
        }

        if (_j06DeferredRestoreTest)
        {
            // This probe writes its capture only to its own user://test file.
            // Do not even open the player database when the hook is run alone.
            Log("sauvegardes : hook de rejeu J06 isolé, base du joueur non ouverte");
            return;
        }

        if (_noSaves && !_checkpointTest && !_namedSavesTest && !_worldSwitchTest
            && !_testamentTest)
        {
            Log("sauvegardes : désactivées par --no-saves");
            return;
        }

        // Test hooks always receive --no-saves from the campaign. They opt into
        // separate test databases instead, so the player's file is never opened.
        if (_checkpointTest || _namedSavesTest || _worldSwitchTest || _testamentTest)
            ResetCheckpointTestDatabase(SavesPath);

        SqliteSessionSnapshotStore store;
        try
        {
            store = new SqliteSessionSnapshotStore(
                SavesPath, SavesToKeep, RecoveryBackupPath);
        }
        catch (Exception exception)
        {
            DisableSaves("configuration_invalide", exception.Message);
            return;
        }

        try
        {
            var opened = await store.InitializeAsync();
            if (opened.IsFailure)
            {
                DisableSaves(
                    opened.Error?.Code ?? "persistence.database_initialize_failed",
                    opened.Error?.Message ?? "la base ne peut pas être ouverte");
                await store.DisposeAsync();
                return;
            }
        }
        catch (Exception exception)
        {
            DisableSaves("persistence.initialize_exception", exception.Message);
            await store.DisposeAsync();
            return;
        }

        _saves = store;
        _saveHistory = new HostSaveHistory(store);
        _writer = new SqliteSessionCaptureWriter(
            store, gameVersion: SaveGameVersion,
            universeContext: EraId,
            contentVersions: _catalog?.DefinitionVersions,
            saveSlotId: SaveSlotId.Default);
        var checkpointWriter = new SqliteSessionCaptureWriter(
            store, gameVersion: SaveGameVersion,
            universeContext: EraId,
            contentVersions: _catalog?.DefinitionVersions,
            saveSlotId: CheckpointSlot);
        _sessionWriter = new HostSessionCaptureWriter(_writer, checkpointWriter);

        var existing = await store.ListAsync(SaveSlotId.Default);
        Log(existing.IsSuccess
            ? $"sauvegardes : {SavesPath} ouvert, {existing.Value.Count} sauvegarde(s) déjà là"
            : $"sauvegardes : ouvert, liste illisible ({existing.Error?.Code})");

        if (store.RecoveredFromBackup)
        {
            Log($"sauvegardes : base restaurée depuis le backup explicite "
                + $"'{store.RecoveryBackupPath}'");
            if (store.LastRecoveryQuarantinePath is { } quarantine)
                Log($"sauvegardes : base corrompue conservée dans '{quarantine}'");
            SetNotice("Base corrompue restaurée depuis le backup explicite.");
        }
    }

    private void DisableSaves(string code, string message)
    {
        _savesUnavailableWarning = $"indisponible ({code})";
        Log($"sauvegardes : {message}; le jeu continue sans sauvegarde ({code})");
        SetNotice("Sauvegardes désactivées : la partie continue sans sauvegarde.");
    }

    /// <summary>
    /// What the startup finds in the database, said out loud. The decision is
    /// taken by <see cref="SessionResume"/>, which refuses a save it cannot read
    /// rather than resuming an older one.
    /// </summary>
    private async Task DecideResumeAsync()
    {
        if (_saves is null)
            return;

        _resume = await SessionResume.DecideAsync(
            _saves, SaveSlotId.Default, _catalog?.DefinitionVersions,
            expectedUniverseContext: EraId,
            allowLegacyUniverseContext: _eraName == ContentEraCatalog.DefaultName);
        if (_resume.Outcome == ResumeOutcome.Resumable
            && _resume.Capture?.ContentVersions is null && _catalog is not null)
        {
            Log("reprise : versions de contenus absentes (sauvegarde legacy)");
        }
        switch (_resume.Outcome)
        {
            case ResumeOutcome.Fresh:
                Log("reprise : aucune sauvegarde, le monde part de zéro");
                break;
            case ResumeOutcome.Resumable when _newGame:
                Log($"reprise : sauvegarde du {Describe(_resume)} ignorée (--new-game)");
                break;
            case ResumeOutcome.Resumable:
                Log($"reprise : sauvegarde du {Describe(_resume)} prête à être reprise");
                break;
            default:
                Log($"reprise : sauvegarde refusée ({_resume.Reason?.Code} - "
                    + $"{_resume.Reason?.Message}), le monde part de zéro");
                break;
        }
    }

    private static string Describe(ResumeDecision decision)
        => decision.Source is { } source
            ? $"{source.SavedAtUtc.ToLocalTime():dd/MM/yyyy HH:mm}, "
                + $"session {source.SessionId.Value:D}, tick {source.SimulationInstant.Ticks}"
            : "une sauvegarde sans métadonnées";

    /// <summary>
    /// The capture the session should be opened on, or null when this run starts a
    /// new world: no save, a refused save, or --new-game all end here.
    /// </summary>
    private SessionCapture? RestorableCapture()
        => _newGame || _resume?.Outcome != ResumeOutcome.Resumable
            ? null
            : _resume.Capture;

    /// <summary>
    /// Says on screen what was resumed, and for how long it will be shown: the
    /// notice fades, the log keeps the detail.
    /// </summary>
    private void AnnounceResume()
    {
        if (!_restored || _resume?.Source is not { } source)
            return;

        var slotSuffix = _resumeSlot == SaveSlotId.Default
            ? string.Empty
            : $" - slot '{_resumeSlot.Value}'";
        SetNotice($"Partie reprise{slotSuffix}, sauvegarde du "
            + $"{source.SavedAtUtc.ToLocalTime():dd/MM/yyyy HH:mm}");
        Log($"reprise : slot '{_resumeSlot.Value}', session {source.SessionId.Value:D}, "
            + $"tick {source.SimulationInstant.Ticks}, "
            + $"sauvegarde du {source.SavedAtUtc.ToLocalTime():dd/MM/yyyy HH:mm}");
    }

    /// <summary>What the session needs to save by itself, or null when it cannot.</summary>
    private SessionSaveOptions? SaveOptions()
        => SaveOptionsForWriter(_sessionWriter);

    private SessionSaveOptions? SaveOptionsForWriter(HostSessionCaptureWriter? writer)
        => writer is null
            ? null
            : new SessionSaveOptions(writer,
                _checkpointTest || _namedSavesTest || _worldSwitchTest || _testamentTest
                    ? null
                    : AutomaticSaveEvery);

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

        if (_worldPanel?.Visible == true)
            await CloseWorldPanelAsync();

        if (_session is not null)
        {
            var saved = await SaveAndStopActiveWorldAsync();
            PollPersistenceWarnings();
            Log(saved.IsSuccess
                ? "sauvegardes : fermeture enregistrée"
                : $"sauvegardes : fermeture refusée ({saved.Error?.Code} - "
                + $"{saved.Error?.Message}), la partie n'est pas enregistrée");
            if (_worldCoordinator is not null)
            {
                _hostWorlds.Clear();
                _hostWorldOrder.Clear();
                _worldCoordinator = null;
            }
        }

        await CloseSavesAsync();

        // Hooks that observe during the run (sprites, appearance) record their checks
        // in the same report: whichever way the run ends, a failed hook leaves a
        // failing exit code instead of a green log.
        GetTree().Quit(_hooks.Checks > 0 && !_hooks.Passed ? 1 : 0);
    }

    /// <summary>
    /// F5 asks for a player-facing name before using the session's ordered save
    /// queue. The actual write remains in <see cref="SaveManuallyAsync"/>.
    /// </summary>
    private void RequestManualSave()
    {
        if (_session is null)
        {
            SetNotice("Pas de session : rien à sauvegarder.");
            return;
        }
        if (_saves is null || _sessionWriter is null)
        {
            SetNotice("Sauvegarde impossible : sauvegardes désactivées.");
            return;
        }
        if (_manualSavePending)
        {
            SetNotice("Sauvegarde : en cours…");
            return;
        }
        if (_saveNamePanel?.Visible == true)
            return;

        EnsureSaveNamePanel().Open();
    }

    private async Task SaveManuallyAsync(SessionCoordinator session, string? saveName = null)
    {
        try
        {
            var saved = saveName is null
                ? await session.SaveAsync(SnapshotKind.Manual)
                : await session.SaveNamedAsync(SnapshotKind.Manual, saveName);
            if (saved.IsSuccess)
            {
                _lastSaveAtUtc = DateTimeOffset.Now;
                Log($"sauvegardes : sauvegarde demandée enregistrée{(saveName is null ? string.Empty : $" sous « {saveName} »")}");
                SetNotice(saveName is null
                    ? "Partie enregistrée."
                    : $"Partie enregistrée sous « {saveName} ».");
                return;
            }

            Log($"sauvegardes : sauvegarde demandée refusée ({saved.Error?.Code} - "
                + $"{saved.Error?.Message})");
            SetNotice($"Sauvegarde impossible : {ContentVocabulary.Explain(saved.Error).Sentence}");
        }
        catch (Exception exception)
        {
            Log($"sauvegardes : exception pendant la sauvegarde : {exception.Message}");
            SetNotice("Sauvegarde impossible : voir le journal.");
        }
        finally
        {
            PollPersistenceWarnings();
            _manualSavePending = false;
        }
    }

    /// <summary>
    /// The last save as the player should read it: what the session reported, and
    /// when. A failure is said, never hidden: a silent loss is the worst kind.
    /// </summary>
    private string SaveLine()
    {
        if (_manualSavePending)
            return "Sauvegarde : en cours…";

        var report = _session?.LastSave;
        var line = report is null
            ? _saves is null
                ? "Sauvegarde : désactivée"
                : "Sauvegarde : aucune encore"
            : report.IsSuccess
                ? $"Sauvegarde : réussie {SaveAge()}"
                : $"Sauvegarde : ÉCHEC {SaveAge()} ({report.Failure?.Code})";

        // Startup notices are transient and can expire while the world is being
        // built. Keep the consequence visible for the whole run as well.
        if (_saves is null && _savesUnavailableWarning is { } unavailable)
            line += $" — {unavailable} ; la partie continue sans sauvegarde";
        if (_saves?.RecoveredFromBackup == true)
            line += " — base restaurée depuis le backup explicite";
        if (_saves?.LastRecoveryBackupError is { } warning)
            line += $" — copie de récupération en échec ({warning.Code})";
        return line;
    }

    private string SaveAge()
    {
        var when = _lastSaveAtUtc is { } moment
            ? $"il y a {(int)(DateTimeOffset.Now - moment).TotalSeconds} s"
            : "à l'instant";
        return when;
    }

    /// <summary>
    /// The store completes secondary backup work on a pool thread. Poll its
    /// warning here, on the Godot thread, and keep the primary-save result
    /// visible even when the secondary copy failed.
    /// </summary>
    private void PollPersistenceWarnings()
    {
        var warning = _saves?.LastRecoveryBackupError;
        if (warning is null)
        {
            _reportedRecoveryBackupWarning = null;
            return;
        }

        var key = $"{warning.Code}|{warning.Message}";
        if (key == _reportedRecoveryBackupWarning)
            return;
        _reportedRecoveryBackupWarning = key;
        Log($"sauvegardes : {warning.Message}; la sauvegarde principale est conservée");
        SetNotice("Sauvegarde principale conservée ; copie de récupération en échec.");
    }

    private async Task CloseSavesAsync()
    {
        if (_saves is null)
            return;

        var store = _saves;
        _saves = null;
        _saveHistory = null;
        _writer = null;
        _sessionWriter = null;
        await store.DisposeAsync();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMCloseRequest)
            _ = SaveAndQuitAsync();
    }
}
