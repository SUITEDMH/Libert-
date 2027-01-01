using Godot;
using Libert.Composition;
using Libert.Content;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Persistence.Snapshots;
using Libert.Persistence.Sqlite;
using Libert.Simulation.Sessions;
using Libert.Simulation.Time;
using Libert.World;

namespace Libert.Host;

/// <summary>
/// Player-facing multi-world workflow. The engine coordinator owns lifecycle
/// and tick routing; this partial keeps the host's stores, writers and views
/// together for the world that is currently displayed.
/// </summary>
public partial class Main
{
    private WorldCoordinator? _worldCoordinator;
    private readonly Dictionary<SessionId, HostWorldEntry> _hostWorlds = [];
    private readonly List<SessionId> _hostWorldOrder = [];
    private WorldSelectionPanel? _worldPanel;
    private SessionId? _worldPanelOriginalId;
    private bool _worldPanelResumeOnClose;
    private bool _worldPanelWasDown;
    private bool _worldPanelBusy;
    private Task? _worldPanelOperation;
    private bool _playerWorldsEnabled;

    // The dedicated hook exercises the same panel and host operations as F8.
    private bool _worldSwitchTest;
    private bool _worldSwitchTestStarted;

    private sealed class HostWorldEntry
    {
        public SessionCoordinator Session { get; set; } = null!;
        public ActivityRuntime? ActivityRuntime { get; set; }
        public EntityStore Store { get; set; } = null!;
        public DynamicRegionStreamer? DynamicRegions { get; set; }
        public EntityId Habitant { get; set; }
        public EntityId Stone { get; set; }
        public EntityId Climate { get; set; }
        public EntityId CampZone { get; set; }
        public ZoneBounds CampBounds { get; set; }
        public MaterializedWorld? WorldContent { get; set; }
        public SqliteSessionCaptureWriter? Writer { get; set; }
        public HostSessionCaptureWriter? SessionWriter { get; set; }
        public SaveSlotId SaveSlot { get; set; } = SaveSlotId.Default;
        public SaveSlotId CheckpointSaveSlot { get; set; } = CheckpointSlot;
        public string ResumeSummary { get; set; } = "partie neuve";
        public bool Restored { get; set; }
        public DateTimeOffset? LastSaveAtUtc { get; set; }
        public bool ManualSavePending { get; set; }
    }

    private static SaveSlotId WorldSaveSlot(SessionId id)
        => SaveSlotId.Parse($"world-{id.Value:D}");

    private static SaveSlotId WorldCheckpointSaveSlot(SessionId id)
        => SaveSlotId.Parse($"world-{id.Value:D}-checkpoint");

    private static string ShortWorldId(SessionId id)
        => id.Value.ToString("D")[..8];

    private HostWorldEntry CaptureWorldEntry(HostWorldEntry? entry = null)
    {
        entry ??= new HostWorldEntry();
        entry.Session = RequireSession();
        entry.ActivityRuntime = _activityRuntime;
        entry.Store = RequireStore();
        entry.SaveSlot = WorldSaveSlot(entry.Session.Id);
        entry.CheckpointSaveSlot = WorldCheckpointSaveSlot(entry.Session.Id);
        entry.DynamicRegions = _dynamicRegions;
        entry.Habitant = _habitant;
        entry.Stone = _stone;
        entry.Climate = _climate;
        entry.CampZone = _campZone;
        entry.CampBounds = _campBounds;
        entry.WorldContent = _worldContent;
        entry.Writer = _writer;
        entry.SessionWriter = _sessionWriter;
        entry.ResumeSummary = _resumeSummary;
        entry.Restored = _restored;
        entry.LastSaveAtUtc = _lastSaveAtUtc;
        entry.ManualSavePending = _manualSavePending;
        return entry;
    }

    private void ApplyWorldEntry(HostWorldEntry entry)
    {
        _session = entry.Session;
        _activityRuntime = entry.ActivityRuntime;
        _store = entry.Store;
        _dynamicRegions = entry.DynamicRegions;
        _habitant = entry.Habitant;
        _stone = entry.Stone;
        _climate = entry.Climate;
        _campZone = entry.CampZone;
        _campBounds = entry.CampBounds;
        _worldContent = entry.WorldContent;
        _writer = entry.Writer;
        _sessionWriter = entry.SessionWriter;
        _resumeSummary = entry.ResumeSummary;
        _restored = entry.Restored;
        _lastSaveAtUtc = entry.LastSaveAtUtc;
        _manualSavePending = entry.ManualSavePending;
        _observedSessionState = null;
        _announcedFirstTick = false;
        ResetMovementFraction();
    }

    private (SqliteSessionCaptureWriter? Writer, HostSessionCaptureWriter? SessionWriter)
        CreateWorldWriters(SessionId id)
    {
        if (_saves is null)
            return (null, null);

        var writer = new SqliteSessionCaptureWriter(
            _saves, gameVersion: SaveGameVersion, universeContext: EraId,
            contentVersions: _catalog?.DefinitionVersions,
            saveSlotId: WorldSaveSlot(id));
        var checkpointWriter = new SqliteSessionCaptureWriter(
            _saves, gameVersion: SaveGameVersion, universeContext: EraId,
            contentVersions: _catalog?.DefinitionVersions,
            saveSlotId: WorldCheckpointSaveSlot(id));
        return (writer, new HostSessionCaptureWriter(writer, checkpointWriter));
    }

    private WorldSelectionPanel EnsureWorldPanel()
    {
        if (_worldPanel is not null)
            return _worldPanel;

        var panel = new WorldSelectionPanel();
        panel.SwitchRequested += id => _worldPanelOperation = SwitchToWorldAsync(id);
        panel.NewWorldRequested += () => _worldPanelOperation = CreateAndSwitchWorldAsync();
        panel.Closed += () => _worldPanelOperation = CloseWorldPanelAsync();
        _worldPanel = panel;
        AddChild(panel);
        return panel;
    }

    private void PollWorldPanelKey()
    {
        if (!_playerWorldsEnabled)
            return;

        var down = Input.IsPhysicalKeyPressed(Key.F8)
            && GetViewport().GuiGetFocusOwner() is not LineEdit;
        if (down && !_worldPanelWasDown)
        {
            if (_worldPanel?.Visible == true)
                _worldPanel.RequestClose();
            else
                _worldPanelOperation = OpenWorldPanelAsync();
        }
        _worldPanelWasDown = down;
    }

    private bool CanOpenWorldPanel()
    {
        if (!_playerWorldsEnabled)
        {
            SetNotice("Le changement de monde n’est pas disponible dans ce mode de diagnostic.");
            return false;
        }
        if (_manualSavePending || _checkpointPending)
        {
            SetNotice("Attendez la fin de la sauvegarde en cours avant de changer de monde.");
            return false;
        }
        return true;
    }

    private async Task EnsureWorldCoordinatorAsync()
    {
        if (_worldCoordinator is not null)
            return;

        var session = RequireSession();
        var wasRunning = session.State == SessionState.Running;
        if (!wasRunning && session.State != SessionState.Paused)
            throw new InvalidOperationException(
                $"La session doit être en pause pour être enregistrée ({session.State}).");

        if (wasRunning)
        {
            var paused = await session.PauseAsync();
            if (paused.IsFailure)
                throw new InvalidOperationException(
                    $"Pause avant enregistrement refusée : {paused.Error?.Code}");
        }

        var coordinator = new WorldCoordinator();
        var registered = false;
        try
        {
            var entry = CaptureWorldEntry();
            var result = await coordinator.RegisterAsync(session);
            if (result.IsFailure)
                throw new InvalidOperationException(
                    $"Enregistrement du monde refusé : {result.Error?.Code} - {result.Error?.Message}");
            registered = true;
            _worldCoordinator = coordinator;
            _hostWorlds[session.Id] = entry;
            _hostWorldOrder.Add(session.Id);
        }
        finally
        {
            // Registration failure leaves the standalone session usable. Do not
            // strand it in pause merely because the panel could not open.
            if (!registered && wasRunning && session.State == SessionState.Paused)
                await session.ResumeAsync();
        }
    }

    private async Task OpenWorldPanelAsync()
    {
        if (!CanOpenWorldPanel() || _worldPanel?.Visible == true || _worldPanelBusy)
            return;

        var panel = EnsureWorldPanel();
        var originalId = _worldCoordinator?.ActiveWorldId ?? RequireSession().Id;
        var resumeOnClose = RequireSession().State == SessionState.Running;
        _worldPanelOriginalId = originalId;
        _worldPanelResumeOnClose = resumeOnClose;
        _worldPanelBusy = true;
        panel.SetBusy(true);
        panel.Show();
        panel.SetStatus("Préparation des mondes…");

        try
        {
            // Events belonging to the outgoing world are dispatched before the
            // host stops feeding it ticks, not after a later world is displayed.
            _events?.DispatchPending();
            await EnsureWorldCoordinatorAsync();
            if (_worldCoordinator is null)
                throw new InvalidOperationException("Le coordinateur de mondes est absent.");

            if (RequireSession().State == SessionState.Running)
            {
                var paused = await _worldCoordinator.PauseActiveAsync();
                if (paused.IsFailure)
                    throw new InvalidOperationException(
                        $"Pause du monde courant refusée : {paused.Error?.Code}");
            }
            else if (RequireSession().State != SessionState.Paused)
            {
                throw new InvalidOperationException(
                    $"Le monde courant n’est pas capturable ({RequireSession().State}).");
            }

            RefreshWorldPanel();
            panel.SetStatus("Choisissez un monde. Aucun changement ne sauvegarde implicitement.");
        }
        catch (Exception exception)
        {
            Log($"mondes : ouverture refusée : {exception.Message}");
            panel.SetStatus($"Ouverture impossible : {exception.Message}");
            if (_worldCoordinator is null)
                panel.Hide();
        }
        finally
        {
            _worldPanelBusy = false;
            panel.SetBusy(false);
        }
    }

    private void RefreshWorldPanel()
    {
        var panel = EnsureWorldPanel();
        var choices = new List<WorldSelectionPanel.WorldChoice>();
        foreach (var id in _hostWorldOrder)
        {
            if (!_hostWorlds.TryGetValue(id, out var entry))
                continue;
            choices.Add(new WorldSelectionPanel.WorldChoice(
                id,
                entry.SessionWriter is null ? "sauvegardes désactivées" : entry.SaveSlot.Value,
                entry.Session.State,
                id == _worldPanelOriginalId));
        }
        panel.SetWorlds(choices);
    }

    private async Task CloseWorldPanelAsync()
    {
        var panel = EnsureWorldPanel();
        if (_worldPanelBusy || !panel.Visible)
            return;

        _worldPanelBusy = true;
        panel.SetBusy(true);
        try
        {
            if (_worldCoordinator is not null && _worldPanelOriginalId is { } original)
            {
                if (_worldPanelResumeOnClose || _worldCoordinator.ActiveWorldId != original)
                {
                    var activated = await _worldCoordinator.ActivateAsync(original);
                    if (activated.IsFailure)
                        throw new InvalidOperationException(
                            $"Reprise du monde courant refusée : {activated.Error?.Code}");
                }
                if (!_worldPanelResumeOnClose && RequireSession().State == SessionState.Running)
                {
                    var paused = await _worldCoordinator.PauseActiveAsync();
                    if (paused.IsFailure)
                        throw new InvalidOperationException(
                            $"Conservation de la pause refusée : {paused.Error?.Code}");
                }

                if (_hostWorlds.TryGetValue(original, out var entry))
                {
                    var sameWorld = _session?.Id == original
                        && ReferenceEquals(_store, entry.Store);
                    var reopenRoom = false;
                    if (!sameWorld)
                    {
                        reopenRoom = _room is not null;
                        if (reopenRoom)
                            ExitRoom();
                    }

                    ApplyWorldEntry(entry);
                    if (!sameWorld)
                        RebindWorldViews(reopenRoom);
                }
            }

            panel.Hide();
            _worldPanelOriginalId = null;
            SetNotice("Panneau des mondes fermé. Aucune sauvegarde implicite.");
        }
        catch (Exception exception)
        {
            Log($"mondes : fermeture refusée : {exception.Message}");
            panel.SetStatus($"Fermeture impossible : {exception.Message}");
        }
        finally
        {
            _worldPanelBusy = false;
            panel.SetBusy(false);
        }
    }

    private async Task SwitchToWorldAsync(SessionId target)
    {
        var panel = EnsureWorldPanel();
        if (_worldPanelBusy)
            return;
        if (!_hostWorlds.ContainsKey(target))
        {
            panel.SetStatus($"Le monde '{target.Value:D}' n’est pas enregistré.");
            return;
        }
        if (_worldCoordinator is null)
        {
            panel.SetStatus("Le coordinateur de mondes n’est pas initialisé.");
            return;
        }

        _worldPanelBusy = true;
        panel.SetBusy(true);
        panel.SetStatus("Changement de monde…");
        try
        {
            var activated = await _worldCoordinator.ActivateAsync(target);
            if (activated.IsFailure)
                throw new InvalidOperationException(
                    $"Activation refusée : {activated.Error?.Code} - {activated.Error?.Message}");

            // Selecting the world that was already paused keeps it paused when
            // the panel closes. A newly selected world starts running explicitly.
            if (target == _worldPanelOriginalId && !_worldPanelResumeOnClose
                && RequireSession().State == SessionState.Running)
            {
                var paused = await _worldCoordinator.PauseActiveAsync();
                if (paused.IsFailure)
                    throw new InvalidOperationException(
                        $"Conservation de la pause refusée : {paused.Error?.Code}");
            }

            var targetEntry = _hostWorlds[target];
            var sameWorld = _session?.Id == target
                && ReferenceEquals(_store, targetEntry.Store);
            if (!sameWorld)
            {
                var reopenRoom = _room is not null;
                if (reopenRoom)
                    ExitRoom();
                ApplyWorldEntry(targetEntry);
                RebindWorldViews(reopenRoom);
            }
            panel.Hide();
            _worldPanelOriginalId = null;
            SetNotice($"Monde {ShortWorldId(target)} actif. Aucune sauvegarde implicite.");
            Log($"mondes : monde {target.Value:D} actif, {ShortWorldId(target)} affiché");
        }
        catch (Exception exception)
        {
            Log($"mondes : changement refusé : {exception.Message}");
            panel.SetStatus($"Changement impossible : {exception.Message}");
        }
        finally
        {
            _worldPanelBusy = false;
            panel.SetBusy(false);
        }
    }

    private async Task CreateAndSwitchWorldAsync()
    {
        var panel = EnsureWorldPanel();
        if (_worldPanelBusy)
            return;
        if (_worldCoordinator is null || _worldPanelOriginalId is not { } currentId)
        {
            panel.SetStatus("Ouvrez d’abord le panneau des mondes.");
            return;
        }

        _worldPanelBusy = true;
        panel.SetBusy(true);
        panel.SetStatus("Création d’un monde neuf…");
        HostWorldEntry? fresh = null;
        var reopenRoom = false;
        try
        {
            if (!_hostWorlds.TryGetValue(currentId, out var current))
                throw new InvalidOperationException("Le monde courant n’est pas enregistré.");
            CaptureWorldEntry(current);
            reopenRoom = _room is not null;
            if (reopenRoom)
                ExitRoom();

            fresh = await BuildFreshWorldEntryAsync(current);
            var registered = await _worldCoordinator.RegisterAsync(fresh.Session);
            if (registered.IsFailure)
                throw new InvalidOperationException(
                    $"Enregistrement du nouveau monde refusé : {registered.Error?.Code}");
            _hostWorlds.Add(fresh.Session.Id, fresh);
            _hostWorldOrder.Add(fresh.Session.Id);

            var activated = await _worldCoordinator.ActivateAsync(fresh.Session.Id);
            if (activated.IsFailure)
                throw new InvalidOperationException(
                    $"Activation du nouveau monde refusée : {activated.Error?.Code}");

            ApplyWorldEntry(fresh);
            RebindWorldViews(reopenRoom);
            panel.Hide();
            _worldPanelOriginalId = null;
            SetNotice($"Nouveau monde {ShortWorldId(fresh.Session.Id)} actif. Aucune sauvegarde implicite.");
            Log($"mondes : nouveau monde {fresh.Session.Id.Value:D} créé et affiché");
        }
        catch (Exception exception)
        {
            if (fresh is not null)
            {
                if (_worldCoordinator?.WorldIds.Contains(fresh.Session.Id) == true)
                {
                    var stopped = await _worldCoordinator.StopAsync(fresh.Session.Id);
                    if (stopped.IsFailure)
                        Log($"mondes : arrêt du nouveau monde refusé : {stopped.Error?.Code}");
                }
                else if (fresh.Session.State != SessionState.Stopped)
                {
                    await fresh.Session.StopAsync();
                }
                _hostWorlds.Remove(fresh.Session.Id);
                _hostWorldOrder.Remove(fresh.Session.Id);
            }

            if (_hostWorlds.TryGetValue(currentId, out var current))
            {
                ApplyWorldEntry(current);
                RebindWorldViews(reopenRoom);
            }
            Log($"mondes : création refusée : {exception.Message}");
            panel.SetStatus($"Création impossible : {exception.Message}");
        }
        finally
        {
            _worldPanelBusy = false;
            panel.SetBusy(false);
        }
    }

    /// <summary>Builds a fresh engine world without presenting it yet. The
    /// current host entry is restored in finally; the caller registers and
    /// activates the returned entry through WorldCoordinator.</summary>
    private async Task<HostWorldEntry> BuildFreshWorldEntryAsync(HostWorldEntry current)
    {
        var sessionId = SessionId.New();
        var (writer, sessionWriter) = CreateWorldWriters(sessionId);
        var store = new EntityStore();
        try
        {
            _session = null;
            _activityRuntime = null;
            _store = store;
            _dynamicRegions = null;
            _habitant = default;
            _stone = default;
            _climate = default;
            _campZone = default;
            _campBounds = default;
            _worldContent = null;
            _writer = writer;
            _sessionWriter = sessionWriter;
            _resumeSummary = "nouveau monde";
            _restored = false;
            _lastSaveAtUtc = null;
            _manualSavePending = false;

            CreateInitialClimate();
            await BuildSessionAsync(
                store: store, sessionWriter: sessionWriter,
                useStartupCapture: false, sessionId: sessionId);
            CreateInhabitant();
            BuildWorldZones();
            MaterializeSocialWorld();
            PlaceAndDress();
            // Apply the same workshop components as a first launch. The temporary
            // avatar is discarded by RebindWorldViews; the components stay in the
            // new store and are rebuilt from there on activation.
            LoadWorkshopAppearance();

            var freshSession = RequireSession();
            if (freshSession.State == SessionState.Running)
            {
                var paused = await freshSession.PauseAsync();
                if (paused.IsFailure)
                    throw new InvalidOperationException(
                        $"Mise en veille du nouveau monde refusée : {paused.Error?.Code}");
            }
            else if (freshSession.State != SessionState.Paused)
            {
                throw new InvalidOperationException(
                    $"Nouveau monde non capturable ({freshSession.State}).");
            }

            var entry = CaptureWorldEntry();
            entry.SaveSlot = WorldSaveSlot(sessionId);
            entry.CheckpointSaveSlot = WorldCheckpointSaveSlot(sessionId);
            return entry;
        }
        catch
        {
            if (_session is not null && _session.State != SessionState.Stopped)
                await _session.StopAsync();
            throw;
        }
        finally
        {
            ApplyWorldEntry(current);
        }
    }

    /// <summary>Rebuilds only Godot views from the active store. No entity is
    /// created or restored here, so switching never duplicates world state.
    /// A room that was open is reopened from the active player's location.</summary>
    private void RebindWorldViews(bool reopenRoom = false)
    {
        ClearWorldViews();
        DrawMap();
        AdoptWorldViews(_restored);
        Show2D();
        ApplyPlayerAppearance();
        BuildAvatar();
        if (reopenRoom)
            TryEnterRoom();
        KeepStatusOnTop();
        ResetMovementFraction();
        UpdatePlayerVisual();
    }

    private void ClearWorldViews()
    {
        if (_room is not null)
        {
            var parent = _room.GetParent();
            if (parent is not null)
                parent.RemoveChild(_room);
            _room.QueueFree();
            _room = null;
        }

        foreach (var overlay in _overlays)
        {
            if (overlay.GetParent() == this)
                RemoveChild(overlay);
            overlay.QueueFree();
        }
        _overlays.Clear();

        foreach (var (_, visual) in _npcs)
        {
            if (visual.GetParent() == this)
                RemoveChild(visual);
            visual.QueueFree();
        }
        _npcs.Clear();

        foreach (var visual in _bushVisuals.Values)
        {
            if (visual.GetParent() == this)
                RemoveChild(visual);
            visual.QueueFree();
        }
        _bushVisuals.Clear();
        _bushes.Clear();

        if (_stoneVisual is not null)
        {
            if (_stoneVisual.GetParent() == this)
                RemoveChild(_stoneVisual);
            _stoneVisual.QueueFree();
            _stoneVisual = null;
        }
        if (_avatar is not null)
        {
            _avatar.Visible = false;
            if (_avatar.Root.GetParent() == this)
                RemoveChild(_avatar.Root);
            _avatar.Root.QueueFree();
            _avatar = null;
        }
        _player?.Hide();
        _visibleNpcs = 0;
        _detailedNpcs = 0;
        _detailedBushes = 0;
        _visibleNpcPositions.Clear();
    }

    private Result<SimulationLoopUpdateResult> UpdateActiveWorld(TimeSpan elapsed)
        => _worldCoordinator is null
            ? RequireSession().Update(elapsed)
            : _worldCoordinator.Update(elapsed);

    private async ValueTask<Result> ResumeSessionThroughCoordinatorAsync(SessionCoordinator session)
        => _worldCoordinator is not null && _hostWorlds.ContainsKey(session.Id)
            ? await _worldCoordinator.ActivateAsync(session.Id)
            : await session.ResumeAsync();

    /// <summary>Closes the active world through the coordinator and stops all
    /// standby worlds without writing their snapshots implicitly.</summary>
    private async Task<Result> SaveAndStopActiveWorldAsync()
    {
        if (_worldCoordinator is null)
            return await RequireSession().SaveAndStopAsync();

        var id = _worldCoordinator.ActiveWorldId ?? _session?.Id;
        if (id is not { } worldId)
            return Result.Failure(new Libert.Core.Results.Error(
                "world.no_active", "No world session is available to save and stop.",
                ErrorSeverity.Warning));

        var saved = await _worldCoordinator.SaveAsync(worldId, SnapshotKind.Automatic);
        if (saved.IsFailure)
            return saved;
        var stopped = await _worldCoordinator.StopAsync(worldId);
        if (stopped.IsFailure)
            return stopped;

        foreach (var other in _worldCoordinator.WorldIds.ToArray())
        {
            var result = await _worldCoordinator.StopAsync(other);
            if (result.IsFailure)
                return result;
        }
        return Result.Success();
    }

    private string WorldStatusLine()
    {
        if (_session is null)
            return "session unique";
        if (_worldCoordinator is null)
        {
            if (!_playerWorldsEnabled)
                return "session unique";
            var destination = _sessionWriter is null
                ? "sauvegardes désactivées"
                : $"slot {WorldSaveSlot(_session.Id).Value}";
            return $"monde {ShortWorldId(_session.Id)} — {destination}";
        }

        var entry = _hostWorlds.GetValueOrDefault(_session.Id);
        var activeDestination = entry?.SessionWriter is null
            ? "sauvegardes désactivées"
            : $"slot {entry?.SaveSlot.Value ?? "inconnu"}";
        return $"{_hostWorlds.Count} monde(s) — actif {ShortWorldId(_session.Id)}"
            + $" — {activeDestination}";
    }
}
