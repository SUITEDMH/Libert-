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

// Opening the session: reading the content document, building the engine, and
// the small readers that stop the host with a clear message when an entry is
// missing or malformed.
public partial class Main
{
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
                else if (argument == "--editor-shot")
                {
                    _editorShot = true;
                    Log("hook de test : capture du panneau de contenu");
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
            _campBounds = new ZoneBounds(10, 10, 40, 40);
            var camp = Zones.Create(_store, "camp", _campBounds, plain.Value);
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
}
