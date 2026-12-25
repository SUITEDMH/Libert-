using Godot;
using Libert.AI;
using Libert.Characters;
using Libert.Composition;
using Libert.Content;
using Libert.Core.Entities;
using Libert.Core.Identity;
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
    private const float PlayerSpeedUnitsPerSecond = 30f;
    private const long WorldMin = 0;
    private const long WorldMax = 100;

    private SessionCoordinator? _session;
    private EntityStore? _store;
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
    private const string EraId = "prehistoire.era.base";
    private const string OutfitFeatureId = "prehistoire.appearance.outfit";
    private const string StoneId = "prehistoire.item.stone";
    private ContentCatalog? _catalog;
    private ContentId _outfitFeature;
    private readonly List<ContentEntry> _outfits = [];
    private readonly List<string> _eraSystems = [];
    private long _interactionReach;
    private long _wanderSpeed;
    private int _lifespanYears;
    private string _stoneLabel = "la pierre";
    private Color _stoneColor = new(0.55f, 0.52f, 0.48f, 1f);
    private bool _customizeWasDown;
    private bool _appearanceTest;
    private bool _appearanceTestRan;
    private bool _spriteTest;

    // First3D activity (ROADMAP: première activité 3D): a stone entity in
    // the camp, pickable with E, mirrored by a2D square and a3D box. Host
    // wiring stays provisional until the content system defines what can
    // be interacted with.
    private EntityId _stone;
    private ColorRect? _stoneVisual;
    private bool _carried;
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
    private int _visibleNpcs;
    private bool _eventsTest;
    private long _eventsLastTick = -1;
    private bool _screenshotTest;
    private bool _editorTest;
    private ContentEditorPanel? _contentPanel;
    private bool _contentToggleWasDown;
    private int _activityStep;
    private bool _announcedFirstTick;
    private bool _journaledFirstFrame;
    // Sub-unit movement not yet converted to whole world units. WorldPosition
    // is integral, so without this accumulator each frame would round to 0
    // and the inhabitant would never move at 30 units per second.
    private Vector2 _moveFraction = Vector2.Zero;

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

        Log("hôte démarré");
        _ = InitializeAsync();
    }

    private async Task InitializeAsync()
    {
        try
        {
            // Headless test hooks: --transition-test walks both directions
            // of the transition through the same methods as the keys, and
            // --task-test runs the background task prototype (ARCH-000 §6).
            foreach (var argument in OS.GetCmdlineUserArgs())
            {
                if (argument == "--transition-test")
                {
                    _testEnterAtTick = 2;
                    _testExitAtTick = 4;
                    Log("hook de test : entrée de la salle au tick 2, sortie au tick 4");
                }
                else if (argument == "--task-test")
                {
                    _taskProbe = new BackgroundTaskProbe(
                        Log,
                        () => _session?.LastCompletedTickIndex,
                        () => _frameCount);
                    Log("hook de test : tâches C# en arrière-plan");
                }
                else if (argument == "--appearance-test")
                {
                    _appearanceTest = true;
                    Log("hook de test : tenue du joueur et vues 2D/3D partagées");
                }
                else if (argument == "--activity-test")
                {
                    _activityTest = true;
                    Log("hook de test : pierre du camp et interaction E");
                }
                else if (argument == "--collision-test")
                {
                    _collisionTest = true;
                    Log("hook de test : zones de collision et objets");
                }
                else if (argument == "--sprite-test")
                {
                    _spriteTest = true;
                    Log("hook de test : sprites CHAR-001 et avatar 2D");
                }
                else if (argument == "--economy-test")
                {
                    _economyTest = true;
                    Log("hook de test : métiers et échanges");
                }
                else if (argument == "--events-test")
                {
                    _eventsTest = true;
                    Log("hook de test : événements de session");
                }
                else if (argument == "--screenshot-test")
                {
                    _screenshotTest = true;
                    Log("hook de test : capture par le moteur");
                }
                else if (argument == "--editor-test")
                {
                    _editorTest = true;
                    Log("hook de test : éditeur de contenu");
                }
            }

            LoadContentCatalog();
            _store = new EntityStore();
            _events = new DomainEventDispatcher();
            _eventSubscriptions.Add(_events.Subscribe<CharacterBorn>(
                "host.log", 0,
                born => Log($"naissance : {born.Name}")));
            _eventSubscriptions.Add(_events.Subscribe<CharacterDied>(
                "host.log", 0,
                died => Log($"décès : {died.Name} à {died.AgeYears} ans")));
            _eventSubscriptions.Add(_events.Subscribe<SeasonChanged>(
                "host.log", 0,
                turned => Log($"saison : {SeasonLabel(turned.Current)}")));
            _eventSubscriptions.Add(_events.Subscribe<WeatherChanged>(
                "host.log", 0,
                turned => Log($"météo : {WeatherLabel(turned.Current)}")));
            _eventSubscriptions.Add(_events.Subscribe<IncidentOccurred>(
                "host.log", 0, struck =>
                {
                    Log($"incident : {struck.Kind} frappe pour"
                        + $" {struck.Magnitude} points");
                    SetNotice("Une tempête vous frappe !");
                }));

            var climate = _store.Create();
            if (!climate.IsSuccess)
                throw new InvalidOperationException(
                    $"Création du climat impossible : {climate.Error?.Code}");
            _climate = climate.Value;
            if (!_store.Set(_climate,
                    new Climate(Season.Spring, WeatherKind.Clear)).IsSuccess)
                throw new InvalidOperationException("Initialisation du climat impossible");
            Log($"saison initiale : {SeasonLabel(Season.Spring)}");

            // One list, owned by the composition root: it holds every codec the
            // modules ship, because the store refuses to capture a component it
            // cannot encode and takes the whole save with it.
            var codecs = SessionCodecs.Build();

            var scheduler = new SimulationScheduler();
            var randomness = new SimulationRandomness();
            if (!scheduler.Register(new EntityStoreSystem(_store, codecs)).IsSuccess)
                throw new InvalidOperationException(
                    "Enregistrement du système de capture impossible");

            // The era declares its systems in the content document; this
            // switch is the only place a system_id becomes a running system.
            foreach (var systemId in _eraSystems)
            {
                Result registered;
                switch (systemId)
                {
                    case "ai.needs":
                        registered = scheduler.Register(new NeedsSystem(_store));
                        break;
                    case "ai.wander":
                        registered = scheduler.Register(
                            new WanderSystem(_store, randomness,
                                _habitant, _simulationRadius));
                        break;
                    case "ai.aging":
                        registered = scheduler.Register(
                            new AgingSystem(_store, _lifespanYears, _events));
                        break;
                    case "ai.weather":
                        registered = scheduler.Register(
                            new WeatherSystem(_store, randomness, _events,
                                _daysPerSeason));
                        break;
                    case "ai.incidents":
                        registered = scheduler.Register(
                            new IncidentSystem(_store, randomness, _events,
                                _stormIncidentChance));
                        break;
                    default:
                        throw new InvalidOperationException(
                            $"Système inconnu dans l'ère préhistoire : {systemId}");
                }

                if (!registered.IsSuccess)
                    throw new InvalidOperationException(
                        $"Enregistrement du système {systemId} impossible : "
                        + registered.Error?.Code);
            }

            _session = new SessionCoordinator(SessionId.New(), scheduler,
                randomness: randomness);
            Log("initialisation de la session…");
            var initialized = await _session.InitializeAsync();
            if (!initialized.IsSuccess)
                throw new InvalidOperationException(
                    $"Initialisation impossible : {initialized.Error?.Code} - {initialized.Error?.Message}");

            var created = CharacterFactory.Create(
                _store, PlayerName, new SimulationInstant(0));
            if (!created.IsSuccess)
                throw new InvalidOperationException(
                    $"Création du personnage impossible : {created.Error?.Code} - {created.Error?.Message}");
            _habitant = created.Value;
            var equipped = _store.Set(_habitant, Needs.Fresh);
            if (!equipped.IsSuccess)
                throw new InvalidOperationException(
                    $"Équipement de l'habitant impossible : {equipped.Error?.Code} - {equipped.Error?.Message}");

            // First map: one plain and a camp nested inside it. Zones are
            // engine entities, created through Libert.World, not hard-coded
            // rectangles in the view.
            var plain = Zones.Create(_store, "plaine", new ZoneBounds(WorldMin, WorldMin, WorldMax, WorldMax));
            if (!plain.IsSuccess)
                throw new InvalidOperationException(
                    $"Création de la zone impossible : {plain.Error?.Code} - {plain.Error?.Message}");
            var camp = Zones.Create(_store, "camp", new ZoneBounds(10, 10, 40, 40), plain.Value);
            if (!camp.IsSuccess)
                throw new InvalidOperationException(
                    $"Création du camp impossible : {camp.Error?.Code} - {camp.Error?.Message}");
            _campZone = camp.Value;

            // Collision zone: the river strip on the east side. Nothing
            // steps into it, neither the player nor the wandering NPCs.
            var water = Zones.Create(_store, "eau",
                new ZoneBounds(90, 20, 96, 80), plain.Value,
                blocksMovement: true);
            if (!water.IsSuccess)
                throw new InvalidOperationException(
                    $"Création de la zone d'eau impossible : {water.Error?.Code} - {water.Error?.Message}");

            // World border: four blocking strips just inside the world
            // bounds. Without them the inhabitant walked to the outermost
            // cells and the avatar was drawn above and beside the map, as
            // if it had left the play area. Two units thick, and the strips
            // never overlap each other, so the zone rules accept all four as
            // children of the plain.
            const long borderThickness = 2;
            var borders = new (string Name, ZoneBounds Bounds)[]
            {
                ("bord_nord", new ZoneBounds(
                    WorldMin, WorldMin,
                    WorldMax, WorldMin + borderThickness - 1)),
                ("bord_sud", new ZoneBounds(
                    WorldMin, WorldMax - borderThickness + 1,
                    WorldMax, WorldMax)),
                ("bord_ouest", new ZoneBounds(
                    WorldMin, WorldMin + borderThickness,
                    WorldMin + borderThickness - 1, WorldMax - borderThickness)),
                ("bord_est", new ZoneBounds(
                    WorldMax - borderThickness + 1, WorldMin + borderThickness,
                    WorldMax, WorldMax - borderThickness)),
            };
            foreach (var (name, bounds) in borders)
            {
                var border = Zones.Create(_store, name, bounds, plain.Value,
                    blocksMovement: true);
                if (!border.IsSuccess)
                    throw new InvalidOperationException(
                        $"Création de la bordure impossible ({name}) : "
                        + $"{border.Error?.Code} - {border.Error?.Message}");
            }

            var placed = _store.Set(_habitant, new Location(new WorldPosition(20, 20)));
            if (!placed.IsSuccess)
                throw new InvalidOperationException(
                    $"Placement de l'habitant impossible : {placed.Error?.Code} - {placed.Error?.Message}");

            var dressed = Appearances.Set(
                _store, _habitant, _outfitFeature, _outfits[0].Id.Value);
            if (!dressed.IsSuccess)
                throw new InvalidOperationException(
                    $"Habillage de l'habitant impossible : {dressed.Error?.Code} - {dressed.Error?.Message}");

            DrawMap();
            SpawnNpcs();
            SpawnStone();

            // Zone overlays and NPC squares were added after the player:
            // keep the player on top of them.
            if (_player is not null)
            {
                RemoveChild(_player);
                AddChild(_player);
            }

            ShowPlayer();
            ApplyPlayerAppearance();
            LoadWorkshopAppearance();
            KeepStatusOnTop();
            if (_spriteTest)
                RunSpriteTest();
            Log($"personnage {PlayerName} : identité, tenue {OutfitLabel(CurrentOutfitIndex())} et vues 2D/3D prêtes");

            Log($"session {_session.Id} initialisée - tick 0");
        }
        catch (Exception exception)
        {
            Log($"échec du démarrage : {exception}");
            GD.PrintErr($"[Libert] échec du démarrage : {exception}");
            _session = null;
            _status!.Text = $"Échec du démarrage :\n{exception.Message}";
        }
    }

    /// <summary>Draws one overlay per zone, deepest last, then the player.</summary>
    private void DrawMap()
    {
        if (_store is null)
            return;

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
                Color = zone.Value.BlocksMovement
                    ? new Color(0.2f, 0.35f, 0.62f, 0.55f)
                    : depth == 0
                        ? new Color(0.25f, 0.35f, 0.45f, 0.35f)
                        : new Color(0.45f, 0.55f, 0.35f, 0.55f),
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

    /// <summary>Loads the shipped prehistoric document and derives every
    /// game constant the host uses from it: era rules, outfit palette and
    /// stone definition. Any refusal stops the startup.</summary>
    private void LoadContentCatalog()
    {
        using var file = Godot.FileAccess.Open(
            "res://content/prehistoire.json", Godot.FileAccess.ModeFlags.Read);
        if (file is null)
            throw new InvalidOperationException(
                $"Lecture du contenu impossible (erreur {Godot.FileAccess.GetOpenError()})");

        var loaded = ContentCatalog.Load(file.GetAsText());
        if (loaded.IsFailure)
            throw new InvalidOperationException(
                $"Catalogue de contenus impossible : {loaded.Error?.Code} - {loaded.Error?.Message}");
        _catalog = loaded.Value;

        var era = RequireEntry(EraId);
        _interactionReach = (long)RequireNumber(era, "interaction_reach_cells");
        _wanderSpeed = (long)RequireNumber(era, "wander_speed_per_second");
        _lifespanYears = (int)RequireNumber(era, "lifespan_years");
        _daysPerSeason = (int)RequireNumber(era, "days_per_season");
        _stormIncidentChance = (double)RequireNumber(era,
            "storm_incident_chance");
        _simulationRadius = (long)RequireNumber(era,
            "simulation_radius_cells");

        var outfitFeature = RequireEntry(OutfitFeatureId);
        _outfitFeature = outfitFeature.Id;
        foreach (var reference in outfitFeature.References)
            _outfits.Add(RequireEntry(reference));
        _outfits.Sort((left, right) => RequireNumber(left, "order")
            .CompareTo(RequireNumber(right, "order")));

        var stone = RequireEntry(StoneId);
        _stoneLabel = RequireText(stone, "label");
        _stoneColor = new Color(
            (float)RequireNumber(stone, "color_r"),
            (float)RequireNumber(stone, "color_g"),
            (float)RequireNumber(stone, "color_b"),
            1f);

        // Systems of the era, in document order: the data names them and
        // the registration switch below wires them.
        foreach (var entry in _catalog.OfCategory(ContentCategory.Simulation))
        {
            if (entry.Era != era.Id)
                continue;
            _eraSystems.Add(RequireText(entry, "system_id"));
        }

        Log($"catalogue de contenus : {_catalog.Count} entrées, ère préhistoire"
            + $" (portée {_interactionReach}, errance {_wanderSpeed},"
            + $" longévité {_lifespanYears} ans,"
            + $" saisons {_daysPerSeason} j, tenues {_outfits.Count},"
            + $" {_stoneLabel},"
            + $" systèmes {string.Join(", ", _eraSystems)})");
        Log($"portée de simulation : {_simulationRadius} cases"
            + " autour du joueur");
    }

    private ContentEntry RequireEntry(string rawId)
        => RequireEntry(ContentId.Parse(rawId));

    private ContentEntry RequireEntry(ContentId id)
    {
        if (_catalog is null)
            throw new InvalidOperationException("Catalogue de contenus non chargé.");
        var result = _catalog.Get(id);
        if (result.IsFailure)
            throw new InvalidOperationException(
                $"Contenu requis absent : {id} ({result.Error?.Code})");
        return result.Value;
    }

    private static decimal RequireNumber(ContentEntry entry, string name)
    {
        var parameter = entry.Parameter(name);
        if (parameter.IsFailure)
            throw new InvalidOperationException(
                $"Paramètre requis '{name}' absent sur {entry.Id}.");
        var number = parameter.Value.AsNumber(name);
        if (number.IsFailure)
            throw new InvalidOperationException(
                $"Paramètre '{name}' de {entry.Id} doit être numérique.");
        return number.Value;
    }

    private static string RequireText(ContentEntry entry, string name)
    {
        var parameter = entry.Parameter(name);
        if (parameter.IsFailure)
            throw new InvalidOperationException(
                $"Paramètre requis '{name}' absent sur {entry.Id}.");
        var text = parameter.Value.AsText(name);
        if (text.IsFailure)
            throw new InvalidOperationException(
                $"Paramètre '{name}' de {entry.Id} doit être textuel.");
        return text.Value;
    }

    /// <summary>Palette des tenues lue dans le catalogue, triée par ordre.</summary>
    private Color OutfitColor(int index) => new(
        (float)RequireNumber(_outfits[index], "color_r"),
        (float)RequireNumber(_outfits[index], "color_g"),
        (float)RequireNumber(_outfits[index], "color_b"),
        1f);

    /// <summary>Libellé français de la tenue affiché dans le statut.</summary>
    private string OutfitLabel(int index)
        => RequireText(_outfits[index], "label");

    /// <summary>Current outfit index read back from the engine component:
    /// the store, not a host field, stays the source of truth.</summary>
    private int CurrentOutfitIndex()
    {
        if (_store is null)
            return 0;
        var features = Appearances.FeaturesOf(_store, _habitant);
        if (features.IsSuccess)
        {
            foreach (var feature in features.Value)
            {
                if (feature.Feature != _outfitFeature)
                    continue;
                for (var index = 0; index < _outfits.Count; index++)
                {
                    if (_outfits[index].Id.Value == feature.Value)
                        return index;
                }
            }
        }

        return 0;
    }

    /// <summary>Pushes the engine appearance to both views: the 2D square
    /// and the 3D cube of the room, one state two renderings.</summary>
    private void ApplyPlayerAppearance()
    {
        var color = OutfitColor(CurrentOutfitIndex());
        if (_player is not null)
            _player.Color = color;
        if (_room is not null)
        {
            _room.SetAvatarColor(color);
            Log($"tenue appliquée en 3D : {OutfitLabel(CurrentOutfitIndex())}");
        }
    }

    /// <summary>Cycles the outfit through the palette: engine write first,
    /// then both views follow the component.</summary>
    private void CycleOutfit()
    {
        if (_store is null)
            return;
        var next = (CurrentOutfitIndex() + 1) % _outfits.Count;
        var set = Appearances.Set(
            _store, _habitant, _outfitFeature, _outfits[next].Id.Value);
        if (set.IsFailure)
        {
            Log($"changement de tenue refusé : {set.Error?.Code}");
            return;
        }

        ApplyPlayerAppearance();
        // With the sprite avatar on screen, the colour change only reaches
        // the 3D cube: the workshop layers carry no catalogue outfit yet.
        Log(_avatar is null
            ? $"tenue changée : {OutfitLabel(next)} (vues 2D et 3D)"
            : $"tenue changée : {OutfitLabel(next)} (vue 3D seulement,"
                + " les couches d'atelier ne portent pas la tenue du catalogue)");
    }

    /// <summary>One status line for the player: identity plus current
    /// outfit, read from the engine every time.</summary>
    private string PlayerLine()
        => $"Joueur : {PlayerName} - tenue {OutfitLabel(CurrentOutfitIndex())}";

    /// <summary>Headless proof for --appearance-test: dump the features,
    /// cycle the outfit twice, then open the room so the cube color has to
    /// follow the same component.</summary>
    private void RunAppearanceTest()
    {
        DumpFeatures("avant");
        CycleOutfit();
        CycleOutfit();
        DumpFeatures("après deux changements");
        TryEnterRoom();
    }

    /// <summary>Logs every recorded appearance feature of the player.</summary>
    private void DumpFeatures(string moment)
    {
        if (_store is null)
            return;
        var features = Appearances.FeaturesOf(_store, _habitant);
        if (features.IsFailure)
        {
            Log($"tenue ({moment}) illisible : {features.Error?.Code}");
            return;
        }

        var parts = new List<string>();
        foreach (var feature in features.Value)
            parts.Add($"{feature.Feature.Value}={feature.Value}");
        Log($"tenue ({moment}) : {(parts.Count > 0 ? string.Join(", ", parts) : "aucune")}");
    }

    /// <summary>
    /// The pickable stone of the first3D activity: a plain Location entity
    /// at (30, 30) in the camp, drawn as a square on the map. Creation
    /// failures stop the startup like every other world fixture.
    /// </summary>
    private void SpawnStone()
    {
        if (_store is null)
            return;

        if (_catalog is null)
            throw new InvalidOperationException("Catalogue de contenus non chargé.");
        var created = _store.Create(
            ContentId.Parse(StoneId), _catalog.Version);
        if (!created.IsSuccess)
            throw new InvalidOperationException(
                $"Création de la pierre impossible : {created.Error?.Code} - {created.Error?.Message}");
        _stone = created.Value;
        var stoneInfo = _store.GetEntity(_stone);

        var placed = _store.Set(_stone, new Location(new WorldPosition(30, 30)));
        if (!placed.IsSuccess)
            throw new InvalidOperationException(
                $"Placement de la pierre impossible : {placed.Error?.Code} - {placed.Error?.Message}");

        _stoneVisual = new ColorRect
        {
            Size = new Vector2(12, 12),
            Color = _stoneColor,
            MouseFilter = MouseFilterEnum.Ignore,
            Position = MapOrigin
                + new Vector2(30 * PixelsPerUnit, 30 * PixelsPerUnit)
                - new Vector2(6, 6)
        };
        AddChild(_stoneVisual);
        Log($"objet du camp posé : {_stoneLabel} à (30, 30)"
            + $" (définition {stoneInfo.Value.DefinitionId}"
            + $" v{stoneInfo.Value.DefinitionVersion})");
    }

    /// <summary>
    /// E: pick the stone up when it is close, or drop it where the player
    /// stands. Every attempt writes the Location component, so both views
    /// and any capture follow the same store.
    /// </summary>
    private void TryInteract()
    {
        if (_store is null || _stone == default)
            return;

        var playerPosition = EffectivePlayerPosition();

        if (_carried)
        {
            var drop = _store.Set(_stone, new Location(playerPosition));
            if (drop.IsFailure)
            {
                Log($"dépose refusée : {drop.Error?.Code}");
                return;
            }

            _carried = false;
            Log($"{_stoneLabel} déposée à ({playerPosition.X}, {playerPosition.Y})");
            SetNotice($"Déposée : {_stoneLabel}.");
            return;
        }

        var stone = _store.Get<Location>(_stone);
        if (stone.IsFailure)
        {
            Log($"{_stoneLabel} illisible : {stone.Error?.Code}");
            return;
        }

        if (!IsWithinReach(playerPosition, stone.Value.Position))
        {
            SetNotice("Rien à portée de main.");
            return;
        }

        var take = _store.Set(_stone, new Location(playerPosition));
        if (take.IsFailure)
        {
            Log($"ramassage refusé : {take.Error?.Code}");
            return;
        }

        _carried = true;
        Log($"{_stoneLabel} ramassée à ({stone.Value.Position.X}, {stone.Value.Position.Y})");
        SetNotice($"Ramassée : {_stoneLabel}.");
    }

    /// <summary>The player position the activity must use: the live cube
    /// while the room is open, the store otherwise.</summary>
    private WorldPosition EffectivePlayerPosition()
    {
        if (_room is not null)
            return _room.GetWorldPosition();
        if (_store is not null)
        {
            var location = _store.Get<Location>(_habitant);
            if (location.IsSuccess)
                return location.Value.Position;
        }

        return new WorldPosition(0, 0);
    }

    /// <summary>Chebyshev reach of two whole cells, from the era rules of
    /// the loaded prehistoric document.</summary>
    private bool IsWithinReach(WorldPosition a, WorldPosition b)
        => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)) <= _interactionReach;

    /// <summary>Keeps the carried stone glued to the player in the store,
    /// then mirrors the store into the2D square and the3D box.</summary>
    private void UpdateStoneState()
    {
        if (_store is null || _stone == default)
            return;

        if (_carried)
        {
            var synced = _store.Set(_stone,
                new Location(EffectivePlayerPosition()));
            if (synced.IsFailure)
                Log($"suivi refusé : {synced.Error?.Code}");
        }

        var stone = _store.Get<Location>(_stone);
        if (stone.IsFailure)
            return;

        var position = stone.Value.Position;
        if (_stoneVisual is not null)
            _stoneVisual.Position = MapOrigin
                + new Vector2(
                    position.X * PixelsPerUnit,
                    position.Y * PixelsPerUnit)
                - new Vector2(6, 6);
        _room?.SetStonePosition(position);
    }

    /// <summary>Hint for the status lines, null when nothing is close
    /// enough to interact with.</summary>
    private string? InteractionHint()
    {
        if (_store is null || _stone == default)
            return null;
        if (_carried)
            return $"E : déposer {_stoneLabel}";

        var stone = _store.Get<Location>(_stone);
        if (stone.IsFailure)
            return null;
        return IsWithinReach(EffectivePlayerPosition(), stone.Value.Position)
            ? $"E : ramasser {_stoneLabel}"
            : null;
    }

    /// <summary>Mirrors the wandering NPCs into the open room: green boxes
    /// that follow their Location components, like the stone.</summary>
    private void UpdateRoomNpcs()
    {
        if (_room is null || _store is null)
            return;

        // Only the wanderers standing in the camp belong to the room.
        // Passing every wanderer put green boxes outside the walls, since
        // the plain is far larger than the camp it is shown as.
        var positions = new List<WorldPosition>(_npcs.Count);
        foreach (var (id, _) in _npcs)
        {
            var location = _store.Get<Location>(id);
            if (!location.IsSuccess)
                continue;

            // Two rules meet here, and both must hold: the room only shows the
            // camp (boxes outside the walls were a defect), and only what is
            // close to the player stays loaded and simulated (ARCH-007).
            var zone = Zones.At(_store, location.Value.Position);
            if (!zone.IsSuccess || zone.Value != _campZone)
                continue;

            if (!Interest.IsNear(_store, _habitant, location.Value.Position,
                    _simulationRadius))
                continue;

            positions.Add(location.Value.Position);
        }

        _room.SetNpcs(positions);
    }

    /// <summary>Logs where the stone is and whether it is carried.</summary>
    private void DumpStone(string moment)
    {
        if (_store is null || _stone == default)
            return;
        var stone = _store.Get<Location>(_stone);
        if (stone.IsSuccess)
            Log($"{_stoneLabel} ({moment}) : ({stone.Value.Position.X}, "
                + $"{stone.Value.Position.Y}){(_carried ? ", portée" : ", au sol")}");
    }

    /// <summary>
    /// Five walkers on the map: engine entities with a Location and a Walker,
    /// mirrored by green squares. Their wander runs in ai.wander like any
    /// other session; the player never carries a Walker, so the system leaves
    /// the keyboard-controlled inhabitant alone.
    /// </summary>
    private void SpawnNpcs()
    {
        if (_store is null)
            return;

        // Three wanderers start inside the camp so the3D room shows them
        // from its first frame; the two others roam the plain.
        var spots = new (long X, long Y)[]
        {
            (15, 15), (33, 18), (25, 25), (70, 30), (80, 80)
        };
        foreach (var (x, y) in spots)
        {
            var created = _store.Create();
            if (!created.IsSuccess)
                throw new InvalidOperationException(
                    $"Création d'un PNJ impossible : {created.Error?.Code}");

            var id = created.Value;
            var position = new WorldPosition(x, y);
            if (!_store.Set(id, new Location(position)).IsSuccess
                || !_store.Set(id, new Walker(
                    position, SpeedPerSecond: _wanderSpeed,
                    CarryUnitTicks: 0)).IsSuccess)
                throw new InvalidOperationException("Équipement d'un PNJ impossible");

            var visual = new ColorRect
            {
                Size = new Vector2(12, 12),
                Color = new Color(0.45f, 0.85f, 0.55f, 1f),
                MouseFilter = MouseFilterEnum.Ignore,
                Position = MapOrigin + new Vector2(
                    x * PixelsPerUnit, y * PixelsPerUnit) - new Vector2(6, 6)
            };
            AddChild(visual);
            _npcs.Add((id, visual));
        }

        Log($"{spots.Length} PNJ en errance ajoutés");
    }

    /// <summary>Shows a line under the status for a moment.</summary>
    private void SetNotice(string text)
    {
        _noticeText = text;
        _noticeExpiresMs = Time.GetTicksMsec() + 2_500;
    }

    /// <summary>
    /// ARCH-001 §13 steps 1 to 5: check the prerequisites (the player must
    /// stand in the camp), keep the session running, build the room at the
    /// zone's size, hide the 2D views and hand the frame to the room. The
    /// 2D views are hidden, never destroyed.
    /// </summary>
    private void TryEnterRoom()
    {
        if (_room is not null || _store is null || _session is null)
            return;

        var location = _store.Get<Location>(_habitant);
        if (!location.IsSuccess)
        {
            SetNotice($"Position illisible : {location.Error?.Code}");
            return;
        }

        var zone = Zones.At(_store, location.Value.Position);
        if (zone.IsFailure || zone.Value != _campZone)
        {
            Log("transition refusée : le joueur n'est pas dans le camp");
            SetNotice("La salle 3D s'ouvre depuis le camp.");
            return;
        }

        var bounds = _store.Get<Zone>(_campZone);
        if (bounds.IsFailure)
        {
            SetNotice($"Camp illisible : {bounds.Error?.Code}");
            return;
        }

        var area = bounds.Value.Bounds;
        _room = new RoomView(area, location.Value.Position);
        GetTree().Root.AddChild(_room);
        Hide2D();
        ApplyPlayerAppearance();
        var stoneAtEntry = _store.Get<Location>(_stone);
        if (stoneAtEntry.IsSuccess)
            _room.SetStonePosition(stoneAtEntry.Value.Position);
            _room.SetStoneColor(_stoneColor);
        _moveFraction = Vector2.Zero;
        Log($"transition vers 3D : salle du camp à "
            + $"({location.Value.Position.X}, {location.Value.Position.Y})");
        Log($"salle 3D construite : sol "
            + $"{area.MaxX - area.MinX + 1}x{area.MaxY - area.MinY + 1} unités");
    }

    /// <summary>
    /// ARCH-001 §13 step 6: the cube's whole-unit position goes back to the
    /// owner module, then the 2D views return. A refused write is logged and
    /// shown, but never traps the player inside the room.
    /// </summary>
    private void ExitRoom()
    {
        if (_room is null || _store is null)
            return;

        var reconciled = _room.GetWorldPosition();
        var stored = _store.Set(_habitant, new Location(reconciled));
        if (stored.IsSuccess)
        {
            Log($"retour vers 2D : position réconciliée "
                + $"({reconciled.X}, {reconciled.Y})");
        }
        else
        {
            Log($"retour vers 2D : réconciliation refusée : {stored.Error?.Code}");
            SetNotice($"Réconciliation refusée : {stored.Error?.Code}");
        }

        _room.QueueFree();
        _room = null;
        Show2D();
        _moveFraction = Vector2.Zero;
        UpdatePlayerVisual();
    }

    /// <summary>
    /// Mode switches: Enter enters the room (edge-triggered so a held key
    /// cannot loop), Escape leaves it. The --transition-test hook does the
    /// same through the same methods, one attempt each, so a headless run
    /// covers both directions without synthetic key events.
    /// </summary>
    private void PollRoomSwitch()
    {
        var enterDown = Input.IsPhysicalKeyPressed(Key.Enter)
            || Input.IsPhysicalKeyPressed(Key.KpEnter);
        if (enterDown && !_enterWasDown && _room is null)
            TryEnterRoom();
        _enterWasDown = enterDown;

        var escapeDown = Input.IsPhysicalKeyPressed(Key.Escape);
        if (escapeDown && !_escapeWasDown && _room is not null)
            ExitRoom();
        _escapeWasDown = escapeDown;

        if (_session?.LastCompletedTickIndex is not { } tick)
            return;

        if (_testEnterAtTick is { } enterAt && !_testEntered && tick >= enterAt)
        {
            _testEntered = true;
            TryEnterRoom();
        }

        if (_testExitAtTick is { } exitAt && !_testExited && tick >= exitAt)
        {
            _testExited = true;
            ExitRoom();
        }

        // --activity-test: walk the whole loop through the same methods the
        // key uses: approach, pick up in2D, enter the room, drop in3D,
        // pick up again while carrying. One attempt each, on tick gates.
        if (_activityTest && !_activityMoved && tick >= 2)
        {
            _activityMoved = true;
            if (_store is not null)
                _ = _store.Set(_habitant,
                    new Location(new WorldPosition(31, 30)));
            Log("hook de test : joueur à (31, 30), à côté de la pierre");
        }

        if (_activityTest && _activityStep < 4 && tick >= 3 + _activityStep)
        {
            if (_activityStep == 1)
                TryEnterRoom();
            else
                TryInteract();
            _activityStep++;
            DumpStone($"activité étape {_activityStep}");
        }

        // --collision-test: the step into the water and the step onto the
        // resting stone must both be refused before entry, while an open
        // cell still takes the step.
        if (_collisionTest)
            RunCollisionTest(tick);

        // --economy-test: a job from the catalog, a stocked resource and
        // one exchange between the player and a wandering NPC.
        if (_economyTest)
            RunEconomyTest(tick);

        // --events-test: one real birth travelling through the dispatcher
        // to the host's own subscriber.
        if (_eventsTest)
            RunEventsTest(tick);
    }

    /// <summary>Job of the player for the status line, from the catalog
    /// label when the entry still exists.</summary>
    private string JobLine()
    {
        if (_store is null || _habitant == default || _catalog is null)
            return "Métier : sans métier";
        var occupation = _store.Get<Occupation>(_habitant);
        if (occupation.IsFailure)
            return "Métier : sans métier";

        var jobId = occupation.Value.Job;
        var fetched = _catalog.Get(jobId);
        if (fetched.IsFailure)
            return $"Métier : {jobId.Value}";

        var label = fetched.Value.Parameter("label");
        return "Métier : " + (label.IsSuccess
            ? label.Value.AsText("label").Value
            : jobId.Value);
    }

    /// <summary>Resources of the player for the status line, with the
    /// catalog labels when they exist.</summary>
    private string StockLineText()
    {
        if (_store is null || _habitant == default || _catalog is null)
            return "Réserve : vide";
        var stock = _store.Get<Stock>(_habitant);
        if (stock.IsFailure || stock.Value.Lines.IsEmpty)
            return "Réserve : vide";

        var parts = new List<string>();
        foreach (var line in stock.Value.Lines)
        {
            var name = line.Resource.Value;
            var fetched = _catalog.Get(line.Resource);
            if (fetched.IsSuccess)
            {
                var label = fetched.Value.Parameter("label");
                if (label.IsSuccess)
                    name = label.Value.AsText("label").Value;
            }

            parts.Add($"{name} ×{line.Quantity}");
        }

        return "Réserve : " + string.Join(", ", parts);
    }

    /// <summary>Headless proof for --economy-test: assigns a catalog job,
    /// stocks a resource and trades some with the first NPC.</summary>
    private void RunEconomyTest(long tick)
    {
        if (_store is null || _habitant == default || _catalog is null)
            return;
        if (tick == _economyLastTick)
            return;
        _economyLastTick = tick;

        var fruit = ContentId.Parse("prehistoire.item.fruit");
        switch (tick)
        {
            case 1:
                Log("économie : début de la vérification");
                break;
            case 2:
            {
                var job = ContentId.Parse("prehistoire.job.gatherer");
                var entry = _catalog.Get(job);
                var assigned = entry.IsSuccess
                    && entry.Value.Category == ContentCategory.Job
                    && Jobs.Assign(_store, _habitant, job,
                            new SimulationInstant(
                                _session?.Clock.CurrentInstant.Ticks ?? 0))
                        .IsSuccess;
                var stocked = Stocks.Add(_store, _habitant, fruit, 3);
                Log($"économie : métier cueilleur assigné = {assigned},"
                    + $" stock fruit à3 = {stocked.IsSuccess}");
                break;
            }
            case 3:
            {
                if (_npcs.Count == 0)
                {
                    Log("économie : aucun PNJ pour l'échange");
                    break;
                }

                var npc = _npcs[0].Id;
                var given = Trades.Give(_store, _habitant, npc, fruit, 1);
                var mine = Stocks.Quantity(_store, _habitant, fruit).Value;
                var theirs = Stocks.Quantity(_store, npc, fruit).Value;
                Log($"économie : échange accepté = {given.IsSuccess},"
                    + $" joueur {mine}, pnj {theirs}");
                break;
            }
            case 4:
                Log("économie : preuves terminées");
                GetTree().Quit();
                break;
        }
    }

    /// <summary>Opens or closes the in-game content editor on the
    /// document the project ships.</summary>
    private void ToggleContentEditor()
    {
        var panel = EnsureContentPanel();
        if (panel is null)
            return;
        if (panel.Visible)
        {
            panel.Hide();
            Log("éditeur : fermé");
            return;
        }

        if (panel.Refresh())
        {
            panel.Show();
            Log($"éditeur : ouvert, {panel.EntryCount} entrées");
        }
        else
        {
            SetNotice("Document illisible, éditeur fermé");
        }
    }

    private ContentEditorPanel? EnsureContentPanel()
    {
        if (_contentPanel is not null)
            return _contentPanel;
        _contentPanel = new ContentEditorPanel(ProjectSettings
            .GlobalizePath("res://content/prehistoire.json"));
        AddChild(_contentPanel);
        return _contentPanel;
    }

    /// <summary>Season and weather of the world for the status line.</summary>
    private string ClimateLine()
    {
        if (_store is null)
            return "Saison : -";
        var climate = _store.Get<Climate>(_climate);
        if (climate.IsFailure)
            return "Saison : -";
        return $"Saison : {SeasonLabel(climate.Value.Season)}"
            + $" - Météo : {WeatherLabel(climate.Value.Weather)}";
    }

    private static string SeasonLabel(Season season) => season switch
    {
        Season.Spring => "printemps",
        Season.Summer => "été",
        Season.Autumn => "automne",
        _ => "hiver"
    };

    private static string WeatherLabel(WeatherKind weather) => weather switch
    {
        WeatherKind.Clear => "soleil",
        WeatherKind.Rain => "pluie",
        _ => "orage"
    };

    /// <summary>Headless proof for --events-test: a real birth through
    /// the dispatcher, heard by the host subscriber.</summary>
    private void RunEventsTest(long tick)
    {
        if (_store is null || _habitant == default || _events is null)
            return;
        if (tick == _eventsLastTick)
            return;
        _eventsLastTick = tick;

        switch (tick)
        {
            case 1:
                Log("événements : début de la vérification");
                break;
            case 2:
            {
                var born = Births.Register(_store, "Pépite",
                    new SimulationInstant(
                        _session?.Clock.CurrentInstant.Ticks ?? 0),
                    events: _events,
                    sessionId: _session?.Id ?? SessionId.New());
                Log($"événements : naissance déclarée = {born.IsSuccess}");
                break;
            }
            case 3:
                Log("événements : preuves terminées");
                GetTree().Quit();
                break;
        }
    }

    /// <summary>Headless proof for --collision-test: logs each refused
    /// and accepted step with the resulting position.</summary>
    private void RunCollisionTest(long tick)
    {
        if (_store is null || _habitant == default)
            return;
        if (tick == _collisionLastTick)
            return;
        _collisionLastTick = tick;

        switch (tick)
        {
            case 1:
                Log("collision : début de la vérification");
                break;
            case 2:
            {
                var placed = _store.Set(_habitant,
                    new Location(new WorldPosition(89, 50)));
                if (placed.IsSuccess)
                    UpdatePlayerVisual();
                Log($"collision : départ (89, 50) posé = {placed.IsSuccess}");
                break;
            }
            case 3:
            {
                var entered = TryStepPlayer(new WorldPosition(90, 50));
                Log($"collision : étape dans l'eau acceptée = {entered},"
                    + $" position {PlayerPositionLine()}");
                break;
            }
            case 4:
            {
                var placed = _store.Set(_habitant,
                    new Location(new WorldPosition(31, 30)));
                if (placed.IsSuccess)
                    UpdatePlayerVisual();
                Log($"collision : départ (31, 30) posé = {placed.IsSuccess}");
                break;
            }
            case 5:
            {
                var onStone = TryStepPlayer(new WorldPosition(30, 30));
                Log($"collision : étape sur la pierre acceptée = {onStone},"
                    + $" position {PlayerPositionLine()}");
                break;
            }
            case 6:
            {
                var open = TryStepPlayer(new WorldPosition(32, 30));
                Log($"collision : étape libre acceptée = {open},"
                    + $" position {PlayerPositionLine()}");
                break;
            }
            case 7:
                Log("collision : preuves terminées");
                GetTree().Quit();
                break;
        }
    }

    private string PlayerPositionLine()
    {
        if (_store is null)
            return "(absent)";
        var location = _store.Get<Location>(_habitant);
        return location.IsSuccess
            ? $"({location.Value.Position.X}, {location.Value.Position.Y})"
            : "(illisible)";
    }

    private void Hide2D()
    {
        _background?.Hide();
        foreach (var overlay in _overlays)
            overlay.Hide();
        foreach (var (_, visual) in _npcs)
            visual.Hide();
        _stoneVisual?.Hide();
        HidePlayer();
    }

    private void Show2D()
    {
        _background?.Show();
        foreach (var overlay in _overlays)
            overlay.Show();
        foreach (var (_, visual) in _npcs)
            visual.Show();
        _stoneVisual?.Show();
        ShowPlayer();
    }

    /// <summary>The view only mirrors the Location components.</summary>
    private void UpdateNpcVisuals()
    {
        if (_store is null)
            return;

        _visibleNpcs = 0;
        foreach (var (id, visual) in _npcs)
        {
            var location = _store.Get<Location>(id);
            if (!location.IsSuccess)
            {
                visual.Hide();
                continue;
            }

            // On-demand view: only the NPCs around the player keep a
            // square on the map (ARCH-007 §3.3).
            if (!Interest.IsNear(_store, _habitant,
                    location.Value.Position, _simulationRadius))
            {
                visual.Hide();
                continue;
            }

            visual.Show();
            _visibleNpcs++;
            visual.Position = MapOrigin + new Vector2(
                    location.Value.Position.X * PixelsPerUnit,
                    location.Value.Position.Y * PixelsPerUnit)
                - visual.Size / 2;
        }
    }

    /// <summary>
    /// The keys that ask for a step: WASD, the arrows, and ZQSD because the
    /// developer machine is on an AZERTY layout. Physical keys are read, so
    /// the letter printed on the cap is what counts, not the layout mapping.
    /// </summary>
    private static (int X, int Y) ReadMoveKeys()
    {
        var x = 0;
        if (Input.IsPhysicalKeyPressed(Key.A) || Input.IsPhysicalKeyPressed(Key.Q)
            || Input.IsPhysicalKeyPressed(Key.Left))
            x -= 1;
        if (Input.IsPhysicalKeyPressed(Key.D) || Input.IsPhysicalKeyPressed(Key.Right))
            x += 1;
        var y = 0;
        if (Input.IsPhysicalKeyPressed(Key.W) || Input.IsPhysicalKeyPressed(Key.Z)
            || Input.IsPhysicalKeyPressed(Key.Up))
            y -= 1;
        if (Input.IsPhysicalKeyPressed(Key.S) || Input.IsPhysicalKeyPressed(Key.Down))
            y += 1;
        return (x, y);
    }

    /// <summary>
    /// Direction and walk frame of the 2D avatar, read from the very keys
    /// that move the character. The engine stores the position and knows
    /// nothing about frames; the view only chooses which cell of the sheet
    /// to show. Standing still resets the cycle and shows the still pose.
    /// </summary>
    private void UpdateAvatarAnimation(double delta)
    {
        if (_avatar is null)
            return;

        var (x, y) = ReadMoveKeys();
        if (x == 0 && y == 0)
        {
            _walkSeconds = 0d;
            _avatar.Idle();
            return;
        }

        _direction = CharacterAvatar.DirectionOf(x, y);
        _walkSeconds += delta;
        _avatar.Walk(_direction, _walkSeconds);
    }

    /// <summary>
    /// Reads the default CHAR-001 workshop state from the shipped content,
    /// records it through the engine bridge, then builds the 2D avatar from
    /// the extracted sprites. A refusal anywhere leaves the placeholder
    /// square: the host shows what the engine accepted, never an appearance
    /// it had to guess.
    /// </summary>
    private void LoadWorkshopAppearance()
    {
        if (_store is null)
            return;

        var state = ReadWorkshopState("res://content/appearance-default.json");
        if (state is null)
        {
            Log("apparence par défaut inutilisable : carré de secours");
            return;
        }

        var applied = WorkshopAppearance.ApplyJson(_store, _habitant, state);
        if (applied.IsFailure)
        {
            Log($"apparence d'atelier refusée : {applied.Error?.Code}"
                + $" - {applied.Error?.Message}");
            return;
        }

        BuildAvatar();
    }

    /// <summary>
    /// Text of the workshop state inside a versioned content document, or
    /// null with a reason in the journal. The document wraps its state under
    /// "state" so that "version" and "date" stay beside it, like every other
    /// content file of the project, and an unknown version is refused rather
    /// than guessed (ARCH-001 section 11).
    /// </summary>
    private string? ReadWorkshopState(string path)
    {
        using var file = Godot.FileAccess.Open(
            path, Godot.FileAccess.ModeFlags.Read);
        if (file is null)
        {
            Log($"contenu absent : {path}");
            return null;
        }

        var text = file.GetAsText();
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(text);
            var root = document.RootElement;
            if (root.ValueKind != System.Text.Json.JsonValueKind.Object)
            {
                Log($"contenu qui n'est pas un objet : {path}");
                return null;
            }

            if (!root.TryGetProperty("version", out var version)
                || version.ValueKind != System.Text.Json.JsonValueKind.Number
                || !version.TryGetInt32(out var number)
                || number != AppearanceDocumentVersion)
            {
                Log($"version de contenu inconnue (attendu {AppearanceDocumentVersion}) : {path}");
                return null;
            }

            if (!root.TryGetProperty("state", out var state)
                || state.ValueKind != System.Text.Json.JsonValueKind.Object)
            {
                Log($"contenu sans état d'atelier : {path}");
                return null;
            }

            return state.GetRawText();
        }
        catch (System.Text.Json.JsonException)
        {
            Log($"contenu illisible : {path}");
            return null;
        }
    }

    /// <summary>
    /// Builds the sprite avatar of the inhabitant from the appearance
    /// features the engine holds: the body key comes from lineage, sex and
    /// age stage, the layers from the appearance.layer.* features, in the
    /// order the bridge recorded them.
    /// </summary>
    private void BuildAvatar()
    {
        if (_store is null)
            return;

        var sprites = _sprites ?? WorkshopSpriteSet.TryLoad();
        if (sprites is null)
        {
            Log("sprites CHAR-001 introuvables : carré de secours");
            return;
        }

        _sprites = sprites;

        var features = Appearances.FeaturesOf(_store, _habitant);
        if (features.IsFailure)
        {
            Log($"apparence illisible : {features.Error?.Code}");
            return;
        }

        string? age = null;
        string? lineage = null;
        string? sex = null;
        var layers = new List<(string Name, string Color)>();
        foreach (var feature in features.Value)
        {
            var key = feature.Feature.Value;
            switch (key)
            {
                case "appearance.age_stage":
                    age = feature.Value;
                    break;
                case "appearance.lineage":
                    lineage = feature.Value;
                    break;
                case "appearance.sex":
                    sex = feature.Value;
                    break;
                default:
                    if (key.StartsWith("appearance.layer.", StringComparison.Ordinal))
                        layers.Add((key["appearance.layer.".Length..], feature.Value));
                    break;
            }
        }

        if (age is null || layers.Count == 0)
        {
            Log("apparence d'atelier incomplète : carré de secours");
            return;
        }

        // A body key is either a baby age stage on its own, or lineage, sex
        // and age stage together. Anything else would build a key such as
        // "-homme-adulte" that no manifest entry carries.
        var isBaby = age is "nouveau_ne" or "quatre_pattes";
        if (!isBaby && (lineage is null || sex is null))
        {
            Log("apparence sans lignée ou sans sexe : carré de secours");
            return;
        }

        var body = isBaby ? age : $"{lineage}-{sex}-{age}";
        var avatar = CharacterAvatar.Build(sprites, body, layers);
        if (avatar is null)
        {
            Log($"corps {body} absent des sprites : carré de secours");
            return;
        }

        if (_avatar is not null)
        {
            RemoveChild(_avatar.Root);
            _avatar = null;
        }

        _avatar = avatar;
        AddChild(_avatar.Root);
        _player?.Hide();
        UpdatePlayerVisual();
        Log($"CHAR-001 : corps {body}, {avatar.LayerCount} couches"
            + $", {avatar.ShadowCount} ombres, sprites dans {sprites.SpriteRoot}");
    }

    /// <summary>
    /// Headless proof for --sprite-test: the manifest is read, the avatar is
    /// built from the engine's appearance, then every direction and every
    /// column of the sheet is selected once. Textures decode on the CPU, so
    /// this runs without a GPU and without looking at the screen, which is
    /// the only way the sprite path can be checked in CI.
    /// </summary>
    private void RunSpriteTest()
    {
        if (_avatar is null)
        {
            Log("test sprites : aucun avatar construit, voir la ligne précédente");
            return;
        }

        var sprites = _sprites;
        Log($"test sprites : corps {_avatar.Body}, {_avatar.LayerCount} couches,"
            + $" {_avatar.ShadowCount} ombres,"
            + $" sprites dans {sprites?.SpriteRoot ?? "(racine inconnue)"}");

        for (var direction = 0; direction < WorkshopSpriteSet.Rows; direction++)
            _avatar.SetCell(direction, 1);
        for (var column = 0; column < WorkshopSpriteSet.Columns; column++)
            _avatar.SetCell(_direction, column);
        _avatar.Idle();

        Log($"test sprites : {WorkshopSpriteSet.Rows} directions et"
            + $" {WorkshopSpriteSet.Columns} colonnes parcourues sans erreur");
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

    /// <summary>Shows the inhabitant in the 2D views: the avatar when the
    /// sprites are there, the placeholder square otherwise.</summary>
    private void ShowPlayer()
    {
        if (_avatar is not null)
        {
            _avatar.Visible = true;
            return;
        }

        _player?.Show();
    }

    /// <summary>Hides the inhabitant in the 2D views, for the room.</summary>
    private void HidePlayer()
    {
        if (_avatar is not null)
        {
            _avatar.Visible = false;
            return;
        }

        _player?.Hide();
    }

    /// <summary>Moves the inhabitant from physical keys (WASD and arrows, plus ZQSD on
    /// AZERTY layouts) and stores the new position in the engine. The view
    /// only mirrors the Location component.
    /// </summary>
    private void MovePlayer(double delta)
    {
        if (_store is null || _player is null)
            return;

        var location = _store.Get<Location>(_habitant);
        if (!location.IsSuccess)
            return;

        var (x, y) = ReadMoveKeys();
        if (x == 0 && y == 0)
            return;

        var length = Mathf.Sqrt(x * x + y * y);
        _moveFraction += new Vector2(x, y) / length
            * (PlayerSpeedUnitsPerSecond * (float)delta);

        var position = location.Value.Position;
        var next = new WorldPosition(
            ClampWorld(position.X + (long)Math.Truncate(_moveFraction.X)),
            ClampWorld(position.Y + (long)Math.Truncate(_moveFraction.Y)));
        _moveFraction.X -= (float)Math.Truncate(_moveFraction.X);
        _moveFraction.Y -= (float)Math.Truncate(_moveFraction.Y);
        if (next == position)
        {
            UpdatePlayerVisual();
            return;
        }

        TryStepPlayer(next);
    }

    /// <summary>One whole-cell step of the player, refused before entry
    /// when the target cell is collision: a blocking zone (the deepest
    /// zone at the point decides) or the stone resting on the ground.
    /// The character never occupies any part of a forbidden cell.</summary>
    private bool TryStepPlayer(WorldPosition next)
    {
        if (_store is null)
            return false;

        var blocked = Zones.IsBlocked(_store, next);
        if (blocked.IsFailure || blocked.Value)
        {
            SetNotice("Impossible d'y entrer.");
            LogRefusal(next, "déplacement refusé : collision sur");
            return false;
        }

        if (!_carried && _stone != default)
        {
            var stone = _store.Get<Location>(_stone);
            if (stone.IsSuccess && stone.Value.Position == next)
            {
                SetNotice("La pierre bloque le passage.");
                LogRefusal(next, "déplacement refusé : obstacle sur");
                return false;
            }
        }

        if (_store.Set(_habitant, new Location(next)).IsSuccess)
        {
            _lastRefusedCell = NoCell;
            UpdatePlayerVisual();
            return true;
        }

        return false;
    }

    /// <summary>
    /// Records one refusal line per refused cell, not one per frame. Holding
    /// a key against a wall used to write sixty lines a second, and every
    /// line rewrites the whole journal file, so the cost grew with the log.
    /// </summary>
    private void LogRefusal(WorldPosition cell, string reason)
    {
        if (_lastRefusedCell == cell)
            return;

        _lastRefusedCell = cell;
        Log($"{reason} ({cell.X}, {cell.Y})");
    }

    private void UpdatePlayerVisual()
    {
        if (_store is null || _player is null)
            return;

        var location = _store.Get<Location>(_habitant);
        if (!location.IsSuccess)
            return;

        var visual = MapOrigin
            + new Vector2(
                (location.Value.Position.X + _moveFraction.X) * PixelsPerUnit,
                (location.Value.Position.Y + _moveFraction.Y) * PixelsPerUnit);
        _player.Position = visual - _player.Size / 2;
        _avatar?.PlaceAt(visual);
    }

    private static long ClampWorld(long value)
        => value < WorldMin ? WorldMin : value > WorldMax ? WorldMax : value;

    private string PositionSummary()
    {
        if (_store is null)
            return "Position inconnue";

        var location = _store.Get<Location>(_habitant);
        if (!location.IsSuccess)
            return $"Position illisible : {location.Error?.Code}";

        var position = location.Value.Position;
        var zone = Zones.At(_store, position);
        var zoneName = "hors zone";
        if (zone.IsSuccess)
        {
            var zoneData = _store.Get<Zone>(zone.Value);
            if (zoneData.IsSuccess)
                zoneName = zoneData.Value.Name;
        }

        return $"Position : ({position.X}, {position.Y}) - zone : {zoneName}";
    }

    public override void _Process(double delta)
    {
        if (_session is null || _status is null || _store is null)
            return;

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

            if (_session.State == SessionState.Running)
            {
                var update = _session.Update(TimeSpan.FromSeconds(delta));
                if (update.IsSuccess)
                {
                    if (!_announcedFirstTick
                        && _session.LastCompletedTickIndex is not null)
                    {
                        _announcedFirstTick = true;
                        Log($"premier tick exécuté (index {_session.LastCompletedTickIndex})");
                    }

                    _taskProbe?.Advance();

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
                    }

                    UpdateStoneState();
                    UpdateRoomNpcs();

                    var needs = _store.Get<Needs>(_habitant);
                    var positionText = PositionSummary();
                    _status.Text =
                        "Libert - hôte Godot\n"
                        + $"Tick : {_session.LastCompletedTickIndex?.ToString() ?? "-"}\n"
                        + $"Horloge : {_session.Clock.CurrentInstant.Ticks} ticks"
                        + $" (vitesse {_session.Clock.Speed.Factor}×)\n"
                        + (needs.IsSuccess
                            ? $"Habitant - faim {needs.Value.Hunger}/100, énergie {needs.Value.Energy}/100"
                            : $"Lecture des besoins impossible : {needs.Error?.Code}")
                        + "\n"
                        + positionText
                        + $"\n{PlayerLine()}"
                        + $"\nPNJ en errance : {_npcs.Count}"
                            + $" (visibles : {_visibleNpcs})"
                        + $"\n{JobLine()} - {StockLineText()}"
                        + $"\n{ClimateLine()}"
                        + "\nDéplacement : ZQSD / WASD / flèches"
                        + " - P : changer la tenue"
                        + " - C : contenu"
                        + (InteractionHint() is { } interaction
                            ? $" - {interaction}"
                            : string.Empty)
                        + (_room is not null
                            ? " - Échap : sortie 3D"
                            : " - Entrée : salle 3D du camp")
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
                    + (_room is not null ? "\nÉchap : sortie 3D" : string.Empty)
                    + noticeLine;
            }

            var failures = _events?.DispatchPending();
            if (failures is { Count: > 0 })
                Log($"événements : {failures.Count} abonnement(s) en échec"
                    + $" sur {failures[0].EventType.Name}"
                    + $" ({failures[0].SubscriberId})");

            // --editor-test: a copy of the document, one staged value,
            // one save through the real rules: the proof runs on the
            // same path a click on Enregistrer takes, minus the repo.
            if (_editorTest && _frameCount == 30)
            {
                var source = ProjectSettings.GlobalizePath(
                    "res://content/prehistoire.json");
                var copy = ProjectSettings.GlobalizePath(
                    "user://editor-test.json");
                try
                {
                    File.Copy(source, copy, overwrite: true);
                }
                catch (Exception exception)
                {
                    Log($"éditeur : copie impossible : {exception.Message}");
                }

                _contentPanel = new ContentEditorPanel(copy);
                AddChild(_contentPanel);
                if (_contentPanel.Refresh())
                {
                    _contentPanel.Show();
                    Log($"éditeur : ouvert sur la copie,"
                        + $" {_contentPanel.EntryCount} entrées");
                }
                else
                {
                    Log("éditeur : ouverture impossible");
                }
            }

            if (_editorTest && _frameCount == 45
                && _contentPanel is not null)
            {
                var staged = _contentPanel.StageValue(
                    "prehistoire.era.base", "wander_speed_per_second", "9");
                Log($"éditeur : valeur9 épinglée = {staged}");
            }

            if (_editorTest && _frameCount == 60
                && _contentPanel is not null)
            {
                var saved = _contentPanel.ApplyChanges();
                Log(saved.IsSuccess
                    ? "éditeur : copie écrite avec les règles"
                    : $"éditeur : refus {saved.Error?.Code}"
                        + $" - {saved.Error?.Message}");
                var copy = ProjectSettings.GlobalizePath(
                    "user://editor-test.json");
                var onDisk = File.Exists(copy)
                    && File.ReadAllText(copy).Contains("\"value\": 9");
                Log($"éditeur : valeur9 sur le disque = {onDisk}");
            }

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
