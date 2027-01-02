using Godot;
using Libert.AI;
using Libert.Characters;
using Libert.Composition;
using Libert.Content;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Diagnostics;
using Libert.Core.Messaging;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Economy;
using Libert.Simulation.Entities;
using Libert.Simulation.Randomness;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.World;

namespace Libert.Host;

/// <summary>
/// Minimal Godot host: starts a Libert session, feeds it wall-clock time every
/// frame, shows the first 2D map (world zones from Libert.World) and lets the
/// player move one inhabitant with the keyboard. The inhabitant's position
/// lives in the engine as a Location component, not in the view.
/// Every step is journaled to user://libert-host.log so a black screen can be
/// diagnosed from the log alone.
/// </summary>
public partial class Main : Control
{
    // First map: world units 0..100 on both axes, drawn at 6 pixels per unit
    // below the status label. Conversions stay in this view; the engine only
    // knows WorldPosition (ARCH-001 §10).
    private static readonly Vector2 MapOrigin = new(16, 120);
    private const float PixelsPerUnit = 6f;
    private static readonly Vector2 NpcSquareSize = new(12, 12);
    private static readonly Vector2 NpcPointSize = new(4, 4);
    private const float PlayerSpeedUnitsPerSecond = 30f;
    private const long WorldMin = 0;
    private const long WorldMax = 100;

    private SessionCoordinator? _session;
    private ActivityRuntime? _activityRuntime;
    private EntityStore? _store;
    private DynamicRegionStreamer? _dynamicRegions;
    private bool _dynamicWorld;
    private EntityId _habitant;
    private readonly List<(EntityId Id, ColorRect Visual)> _npcs = [];
    private readonly List<Control> _overlays = [];
    private RoomView? _room;
    private Label? _status;
    private ColorRect? _background;
    private ColorRect? _player;

    // Shared player appearance (ROADMAP: personnage jouable et
    // personnalisation partagée 2D/3D): one engine component, two views.
    // Every constant below comes from the shipped prehistoric document
    // once LoadContentCatalog has accepted it (phase 4).
    /// <summary>Only the content version this host knows how to read.</summary>
    private const int AppearanceDocumentVersion = 1;

    private const string PlayerName = "habitant";
    private string _eraName = ContentEraCatalog.DefaultName;
    private string? _requestedEra;
    private string _contentDocumentPath = "res://content/prehistoire.json";
    private string EraId => $"{_eraName}.era.base";
    private string OutfitFeatureId => $"{_eraName}.appearance.outfit";
    private string StoneId => $"{_eraName}.item.stone";
    private string CampZoneId => $"{_eraName}.zone.camp";
    private string FruitEntryId => $"{_eraName}.item.fruit";
    private string GathererJobId => $"{_eraName}.job.gatherer";
    private ContentCatalog? _catalog;
    private NpcHabitCatalog _npcHabits = NpcHabitCatalog.Default;
    private MaterializedWorld? _worldContent;
    private ContentId _outfitFeature;
    private readonly List<ContentEntry> _outfits = [];
    private readonly List<string> _eraSystems = [];
    private long _interactionReach;
    private long _wanderSpeed;
    private int _lifespanYears;
    private string _stoneLabel = "la pierre";
    private Color _stoneColor = new(0.55f, 0.52f, 0.48f, 1f);

    private readonly List<EntityId> _bushes = [];
    private readonly Dictionary<EntityId, ColorRect> _bushVisuals = [];

    /// <summary>The fruit of the document, read once at startup; null when it has none.</summary>
    private ContentId? _fruitId;

    private ContentId? FruitId => _fruitId;
    private bool _customizeWasDown;
    private bool _appearanceTest;
    private bool _appearanceTestRan;
    private bool _spriteTest;

    // First3D activity (ROADMAP: première activité 3D): a stone entity in
    // the camp, pickable with E, mirrored by a2D square and a3D box. Its
    // carried state is persisted by the world CarriedBy component.
    private EntityId _stone;
    private ColorRect? _stoneVisual;
    private bool _interactWasDown;
    private bool _activityTest;
    private bool _activityMoved;
    private bool _collisionTest;
    private long _collisionLastTick = -1;
    private bool _economyTest;
    private long _economyLastTick = -1;
    private DomainEventDispatcher? _events;
    private readonly List<IDisposable> _eventSubscriptions = [];
    private EntityId _climate;
    private int _daysPerSeason = 3;
    private double _stormIncidentChance = 0.5;
    private long _simulationRadius = 12;
    private long _presentationRadiusCells = 12;
    // Presentation-only LOD radius. It is derived from the content radius and
    // can be tuned without changing simulation selection or the archive.
    private long _detailRadiusCells = 6;
    private bool _lodEnabled = true;
    private WorldPosition? _benchmarkFocusPoint;
    private int _visibleNpcs;
    private int _detailedNpcs;
    private int _detailedBushes;
    private bool _eventsTest;
    private long _eventsLastTick = -1;
    private bool _screenshotTest;
    private bool _viewBenchmark;
    private bool _viewBenchmarkStarted;
    private bool _viewBenchmarkRunning;
    private bool _editorTest;
    private bool _editorShot;
    private bool _noSaves;
    private bool _saveWasDown;
    private readonly HookReport _hooks = new();
    private bool _heardBirth;
    private bool _newGame;
    private bool _marketLegacyInitialization;
    private ContentEditorPanel? _contentPanel;
    private bool _contentToggleWasDown;
    private int _activityStep;
    private bool _announcedFirstTick;
    private bool _journaledFirstFrame;
    // Sub-unit movement not yet converted to whole world units. WorldPosition
    // is integral, so without this accumulator each frame would round to 0
    // and the inhabitant would never move at 30 units per second.
    private readonly MovementAccumulator _movementAccumulator = new();
    private Vector2 _moveFraction = Vector2.Zero;
    private bool _resumeKeyWasDown;
    private bool _resumePending;
    private SessionState? _observedSessionState;

    // CHAR-001 sprites: the avatar is a stack of tinted layer sprites read
    // from the engine's appearance features. The square stays the fallback
    // whenever the generated sprites are absent, so the game still runs on
    // a fresh clone that has not run the extractor.
    private WorkshopSpriteSet? _sprites;
    private CharacterAvatar? _avatar;
    private int _direction = 4;
    private double _walkSeconds;

    // Last cell whose step was refused, so a key held against a wall writes
    // one journal line instead of one per frame.
    private static readonly WorldPosition NoCell = new(long.MinValue, long.MinValue);
    private WorldPosition _lastRefusedCell = NoCell;
    private readonly List<string> _log = [];
    private EntityId _campZone;

    // Bounds of the camp zone, read once when the camp is created: the room
    // used to ask Zones.At for every NPC on every frame, which allocates and
    // walks every zone in the store just to compare one rectangle.
    private ZoneBounds _campBounds;

    // Reused between frames: the visible NPC list is rebuilt, not reallocated.
    private readonly List<WorldPosition> _visibleNpcPositions = [];

    // The status label is text: rebuilding it on every frame allocates a dozen
    // strings for a value that changes a few times per second.
    private const int HudRefreshMs = 200;
    private ulong _hudRefreshedMs;
    private bool _enterWasDown;
    private bool _escapeWasDown;
    private string? _noticeText;
    private ulong _noticeExpiresMs;
    private long? _testEnterAtTick;
    private long? _testExitAtTick;
    private bool _testEntered;
    private BackgroundTaskProbe? _taskProbe;
    private long _frameCount;
    private bool _testExited;

    public override void _Ready()
    {
        // The Status label is declared in the scene, so the window shows
        // something even if this script never runs. The root must be a
        // Control (a CanvasItem): a Label under a plain Node is never drawn.
        _status = GetNodeOrNull<Label>("Status");
        if (_status is null)
        {
            _status = new Label
            {
                Position = new Vector2(16, 16),
                MouseFilter = MouseFilterEnum.Ignore
            };
            _status.AddThemeFontSizeOverride("font_size", 20);
            _status.AddThemeColorOverride("font_color", Colors.White);
            AddChild(_status);
        }

        // Distinct from the scene default: if this text is on screen, the
        // script ran. If the scene default is still shown, the assembly is
        // stale and Godot has not rebuilt it.
        _status.Text = "Script chargé - démarrage…";

        // The scene's fullscreen backdrop: it must leave with the 2D views
        // or it repaints over the 3D room on every frame (ARCH-001 §13
        // step 4 hides the views, it never destroys them).
        _background = GetNodeOrNull<ColorRect>("Background");

        // Placeholder for the playable inhabitant (CHAR-001 will replace it
        // once exported). It is drawn on top of the zone overlays.
        _player = new ColorRect
        {
            Size = new Vector2(18, 18),
            Color = new Color(1f, 0.65f, 0.2f, 1f),
            MouseFilter = MouseFilterEnum.Ignore
        };
        AddChild(_player);
        _player.Hide();

        // Before the first await: every continuation of the startup and of the
        // saves must come back to this thread.
        InstallMainThreadContext();

        // The window closing asks us to save before leaving. Left on its default,
        // the engine quits on the close request and the closing save would race an
        // exiting process: the save gives up by itself in about five seconds, so
        // the window can always be closed.
        GetTree().AutoAcceptQuit = false;

        Log("hôte démarré");
        _ = InitializeAsync();
    }

    /// <summary>Draws one overlay per zone, deepest last, then the player.</summary>
    /// <summary>
    /// What the ground looks like. The terrain decides it now: water reads as water
    /// even when a river is walkable, because "what is this made of" and "may I walk
    /// on it" are two different questions.
    /// </summary>
    private static Color TerrainColour(Zone zone, int depth)
        => zone.Terrain switch
        {
            TerrainKind.Water => new Color(0.2f, 0.35f, 0.62f, 0.55f),
            TerrainKind.Forest => new Color(0.18f, 0.42f, 0.22f, 0.55f),
            TerrainKind.Rock => new Color(0.45f, 0.45f, 0.47f, 0.65f),
            TerrainKind.Camp => new Color(0.52f, 0.45f, 0.32f, 0.6f),
            _ => depth == 0
                ? new Color(0.25f, 0.35f, 0.45f, 0.35f)
                : new Color(0.45f, 0.55f, 0.35f, 0.55f)
        };

    private void DrawMap()
    {
        if (_store is null)
            return;

        // Dynamic projection can change the loaded zones. Rebuild only the
        // overlays owned by the map, never the player or the status views.
        foreach (var overlay in _overlays)
        {
            RemoveChild(overlay);
            overlay.QueueFree();
        }
        _overlays.Clear();

        foreach (var id in _store.With<Zone>())
        {
            var zone = _store.Get<Zone>(id);
            if (!zone.IsSuccess)
                continue;

            var bounds = zone.Value.Bounds;
            var ancestors = Zones.Ancestors(_store, id);
            var depth = ancestors.IsSuccess ? ancestors.Value.Length : 0;
            var overlay = new ColorRect
            {
                Position = MapOrigin + new Vector2(
                    bounds.MinX * PixelsPerUnit, bounds.MinY * PixelsPerUnit),
                Size = new Vector2(
                    (bounds.MaxX - bounds.MinX + 1) * PixelsPerUnit,
                    (bounds.MaxY - bounds.MinY + 1) * PixelsPerUnit),
                Color = TerrainColour(zone.Value, depth),
                MouseFilter = MouseFilterEnum.Ignore
            };
            _overlays.Add(overlay);
            AddChild(overlay);
        }

        // Zone overlays added after the player would cover it; keep it on top.
        if (_player is not null)
        {
            RemoveChild(_player);
            AddChild(_player);
        }

        UpdatePlayerVisual();
    }

    /// <summary>Shows a line under the status for a moment.</summary>
    private void SetNotice(string text)
    {
        _noticeText = text;
        _noticeExpiresMs = Time.GetTicksMsec() + 2_500;
    }

    /// <summary>
    /// The status label belongs above the map. The scene declares it before
    /// the host adds the zone overlays, the NPC squares and the avatar, so
    /// without this the semi-transparent overlays paint over the text.
    /// </summary>
    private void KeepStatusOnTop()
    {
        if (_status is not null && _status.GetParent() == this)
            MoveChild(_status, GetChildCount() - 1);
    }

    public override void _Process(double delta)
    {
        // Continuations come first: a save that finished on a pool thread waits
        // here to touch the scene.
        PumpMainThreadContext();
        PollPersistenceWarnings();

        if (_session is null || _status is null || _store is null)
            return;

        PollWorldPanelKey();
        if (_worldPanel?.Visible == true)
            return;

        PollJ06Commands();

        if (_viewBenchmarkRunning)
            return;
        if (_viewBenchmark && !_viewBenchmarkStarted
            && _session.State == SessionState.Running)
        {
            _viewBenchmarkStarted = true;
            _viewBenchmarkRunning = true;
            _ = RunViewBenchmarkAsync();
            return;
        }

        if (_observedSessionState != _session.State)
        {
            Log($"session : état {_session.State}");
            _observedSessionState = _session.State;
        }

        _frameCount++;

        if (!_journaledFirstFrame)
        {
            _journaledFirstFrame = true;
            Log("premier passage de _Process");
        }

        try
        {
            var noticeLine = Time.GetTicksMsec() < _noticeExpiresMs
                && _noticeText is not null
                ? $"\n{_noticeText}"
                : string.Empty;

            // Mode switches run in every session state: leaving the room must
            // never be blocked by a paused or faulted session (ARCH-001 §13
            // step 6), and the test hooks stay usable for diagnostics.
            PollRoomSwitch();
            PollResumeKey();
            PollCheckpointKey();
            PollSaveHistoryKey();
            PollTestamentKey();

            if (_session.State == SessionState.Running)
            {
                var update = UpdateActiveWorld(TimeSpan.FromSeconds(delta));
                if (update.IsSuccess && _session.State == SessionState.Running)
                {
                    if (!_announcedFirstTick
                        && _session.LastCompletedTickIndex is not null)
                    {
                        _announcedFirstTick = true;
                        Log($"premier tick exécuté (index {_session.LastCompletedTickIndex})");
                    }

                    _taskProbe?.Advance();
                    if (_j06ActivityTest && _session.LastCompletedTickIndex is { } j06Tick)
                        RunJ06ActivityTest(j06Tick);

                    // Personalization key, edge-triggered and usable with
                    // the room open so the 3D cube recolors live.
                    var customizeDown = Input.IsPhysicalKeyPressed(Key.P);
                    if (customizeDown && !_customizeWasDown)
                        CycleOutfit();
                    _customizeWasDown = customizeDown;

                    // Activity key, edge-triggered, works in2D and in the
                    // room alike: the store write is the same either way.
                    var interactDown = Input.IsPhysicalKeyPressed(Key.E);
                    if (interactDown && !_interactWasDown)
                        TryInteract();
                    _interactWasDown = interactDown;

                    PollSocialCommands();

                    // Save key, edge-triggered: writing now is the one thing a
                    // player should be able to ask for before a risky moment.
                    // F5 and not S: S already walks the player down.
                    var saveDown = Input.IsPhysicalKeyPressed(Key.F5);
                    if (saveDown && !_saveWasDown)
                        RequestManualSave();
                    _saveWasDown = saveDown;

                    // Content editor key: only while typing is elsewhere,
                    // only in the 2D view, edge-triggered like the rest.
                    var contentDown = Input.IsPhysicalKeyPressed(Key.C)
                        && GetViewport().GuiGetFocusOwner() is not LineEdit;
                    if (contentDown && !_contentToggleWasDown
                        && _room is null)
                        ToggleContentEditor();
                    _contentToggleWasDown = contentDown;

                    if (_appearanceTest && !_appearanceTestRan)
                    {
                        _appearanceTestRan = true;
                        RunAppearanceTest();
                    }

                    if (_room is null)
                    {
                        MovePlayer(delta);
                        UpdateAvatarAnimation(delta);
                        UpdateNpcVisuals();
                        UpdateBushVisuals();
                    }

                    UpdateStoneState();
                    UpdateCarriedObjects();
                    UpdateRoomNpcs();

                    // The label is rebuilt a few times per second, not on every
                    // frame: the text, the needs it reads and the position line
                    // cost a dozen allocations for a value the eye cannot tell
                    // apart between two frames.
                    var nowMs = Time.GetTicksMsec();
                    if (nowMs - _hudRefreshedMs >= HudRefreshMs)
                    {
                        _hudRefreshedMs = nowMs;
                        _status.Text = BuildStatusText(noticeLine);
                    }
                }
                else if (update.IsSuccess)
                {
                    // A system requested Paused during this tick. Do not apply
                    // player commands or movement after that transition.
                    _status.Text = $"État : {_session.State}"
                        + (_session.FailureReason is { } failure
                            ? $"\n{failure.Code} - {failure.Message}"
                            : string.Empty)
                        + $"\n{PlayerLine()}"
                        + (InteractionHint() is { } interaction
                            ? $"\n{interaction}"
                            : string.Empty)
                        + (_session.State == SessionState.Paused
                            ? "\nEspace : reprendre la simulation"
                            : string.Empty)
                        + (_room is not null ? "\nÉchap : sortie 3D" : string.Empty)
                        + noticeLine;
                }
                else
                {
                    Log($"erreur de tick : {update.Error?.Code} - {update.Error?.Message}");
                    _status.Text = $"Erreur de tick : {update.Error?.Code}\n"
                        + $"{update.Error?.Message}"
                        + noticeLine;
                }
            }
            else
            {
                _status.Text = $"État : {_session.State}"
                    + (_session.FailureReason is { } failure
                        ? $"\n{failure.Code} - {failure.Message}"
                        : string.Empty)
                    + $"\n{PlayerLine()}"
                    + (InteractionHint() is { } interaction
                        ? $"\n{interaction}"
                        : string.Empty)
                    + (_session.State == SessionState.Paused
                        ? "\nEspace : reprendre la simulation"
                        : string.Empty)
                    + (_room is not null ? "\nÉchap : sortie 3D" : string.Empty)
                    + noticeLine;
            }

            var failures = _events?.DispatchPending();
            if (failures is { Count: > 0 })
                Log($"événements : {failures.Count} abonnement(s) en échec"
                    + $" sur {failures[0].EventType.Name}"
                    + $" ({failures[0].SubscriberId})");

            RunEditorHooks();

            // --screenshot-test: the engine saves its own frame. The X
            // root captures (scrot) go stale under a bare Xvfb, so the
            // trustworthy picture of the window comes from inside it.
            if (_screenshotTest && _frameCount == 150)
            {
                var image = GetViewport().GetTexture().GetImage();
                var path = ProjectSettings.GlobalizePath(
                    "user://capture-test.png");
                var saved = image.SavePng(path);
                Log(saved == Godot.Error.Ok
                    ? $"capture moteur : {path}"
                    : $"capture moteur impossible : {saved}");
            }

            if (_screenshotTest && _frameCount >= 160)
                GetTree().Quit();
        }
        catch (Exception exception)
        {
            Log($"erreur de boucle : {exception}");
            GD.PrintErr($"[Libert] erreur de boucle : {exception}");
            _session = null;
            _activityRuntime = null;
            _status.Text = $"Erreur de boucle :\n{exception.Message}";
        }
    }

    public override void _ExitTree()
    {
        // Quitting must stop the workers cleanly even if the prototype's
        // phases were still running (ARCH-000 §6: tasks are cancellable).
        _taskProbe?.Dispose();
        foreach (var subscription in _eventSubscriptions)
            subscription.Dispose();
        _eventSubscriptions.Clear();
    }

    // The journal is rewritten in full on every line, so it stays bounded:
    // a later session step that logs a lot would otherwise turn each write
    // into a copy of everything logged since the start.
    private const int MaxLogEntries = 400;

    private void Log(string line)
    {
        var entry = $"{DateTimeOffset.Now:O} {line}";
        GD.Print($"[Libert] {line}");
        _log.Add(entry);
        if (_log.Count > MaxLogEntries)
            _log.RemoveRange(0, _log.Count - MaxLogEntries);
        try
        {
            using var file = Godot.FileAccess.Open(
                "user://libert-host.log", Godot.FileAccess.ModeFlags.Write);
            if (file is null)
            {
                GD.PrintErr($"[Libert] journal impossible (erreur {Godot.FileAccess.GetOpenError()})");
                return;
            }

            foreach (var existing in _log)
                file.StoreLine(existing);
        }
        catch (Exception exception)
        {
            GD.PrintErr($"[Libert] journal indisponible : {exception.Message}");
        }
    }
}
