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
using Libert.Persistence.Snapshots;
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
            ReadTestHooks();
            LoadContentCatalog();
            BuildStore();
            await OpenSavesAsync();
            await SelectResumeAsync();
            BuildEventLog();
            if (RestorableCapture() is null)
                CreateInitialClimate();
            await BuildSessionAsync();
            if (!_restored)
            {
                CreateInhabitant();
                BuildWorldZones();
                MaterializeSocialWorld();
                PlaceAndDress();
            }

            PresentWorld();
            SynchronizeDynamicRegions();
            AnnounceResume();
            Log($"session {RequireSession().Id} initialisée - tick 0");
        }
        catch (Exception exception)
        {
            Log($"échec du démarrage : {exception}");
            GD.PrintErr($"[Libert] échec du démarrage : {exception}");
            _session = null;
            _activityRuntime = null;
            if (_status is not null)
                _status.Text = $"Échec du démarrage :\n{exception.Message}";
            else
                GD.PrintErr($"[Libert] échec du démarrage avant le statut : {exception.Message}");
            // A startup refusal is a verdict, not a blank running window. In
            // particular an unknown --era must give headless callers a failure
            // exit code instead of leaving them waiting for a session that cannot
            // exist.
            GetTree().Quit(1);
        }
    }

    /// <summary>Headless test hooks: each flag arms one scenario the engine runs on its own.</summary>
    private void ReadTestHooks()
    {
        var arguments = OS.GetCmdlineUserArgs();
        for (var index = 0; index < arguments.Length; index++)
        {
            var argument = arguments[index];
            if (argument == "--recovery-backup"
                || argument.StartsWith("--recovery-backup=", StringComparison.Ordinal))
            {
                if (_recoveryBackupArgument is not null)
                    throw new InvalidOperationException(
                        "L'option --recovery-backup ne peut pas être répétée.");

                string backupPath;
                if (argument == "--recovery-backup")
                {
                    if (index + 1 >= arguments.Length
                        || arguments[index + 1].StartsWith("--", StringComparison.Ordinal))
                        throw new InvalidOperationException(
                            "L'option --recovery-backup attend un chemin de backup explicite.");
                    backupPath = arguments[++index];
                }
                else
                {
                    backupPath = argument["--recovery-backup=".Length..];
                }

                if (string.IsNullOrWhiteSpace(backupPath))
                    throw new InvalidOperationException(
                        "L'option --recovery-backup attend un chemin non vide.");
                _recoveryBackupArgument = backupPath;
                Log($"sauvegardes : backup de récupération explicite '{backupPath}'");
                continue;
            }

            if (argument == "--era" || argument.StartsWith("--era=", StringComparison.Ordinal))
            {
                if (_requestedEra is not null)
                    throw new InvalidOperationException("L'option --era ne peut pas être répétée.");
                if (argument == "--era")
                {
                    if (index + 1 >= arguments.Length)
                        throw new InvalidOperationException(
                            "L'option --era attend une ère : prehistoire ou neolithique.");
                    _requestedEra = arguments[++index];
                }
                else
                {
                    _requestedEra = argument["--era=".Length..];
                }
                continue;
            }

            if (argument == "--market-legacy-init")
            {
                if (_marketLegacyInitialization)
                    throw new InvalidOperationException(
                        "L'option --market-legacy-init ne peut pas être répétée.");
                _marketLegacyInitialization = true;
                Log("reprise : initialisation explicite du marché legacy demandée");
                continue;
            }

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
            else if (argument == "--deferred-activity-test")
            {
                _deferredActivityTest = true;
                Log("hook de test : ramasser un fruit par activité différée");
            }
            else if (argument == "--j06-activity-test")
            {
                _j06ActivityTest = true;
                Log("hook de test : panneau J06 et exécution immediate d’un geste");
            }
            else if (argument == "--j06-deferred-restore-test")
            {
                _j06DeferredRestoreTest = true;
                Log("hook de test : rejeu d’une chasse J06 après sauvegarde restaurée");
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
            else if (argument == "--social-test")
            {
                _socialTest = true;
                Log("hook de test : commandes et refus sociaux");
            }
            else if (argument == "--testament-test")
            {
                _testamentTest = true;
                Log("hook de test : panneau du testament et enregistrement moteur");
            }
            else if (argument == "--screenshot-test")
            {
                _screenshotTest = true;
                Log("hook de test : capture par le moteur");
            }
            else if (argument == "--view-benchmark")
            {
                _viewBenchmark = true;
                Log("benchmark de rendu : médianes 2D/3D avec et sans LOD");
            }
            else if (argument == "--editor-test")
            {
                _editorTest = true;
                Log("hook de test : éditeur de contenu");
            }
            else if (argument == "--carried-resume-test")
            {
                _resumeTest = true;
                _carriedResumeTest = true;
                Log("hook de test : reprise d'une pierre portée");
            }
            else if (argument == "--resume-test")
            {
                _resumeTest = true;
                Log("hook de test : reprise après sauvegarde");
            }
            else if (argument == "--checkpoint-test")
            {
                _checkpointTest = true;
                Log("hook de test : checkpoint distinct, isolé et non destructif");
            }
            else if (argument == "--slots-test")
            {
                _slotsTest = true;
                Log("hook de test : choix exact d'un slot et refus adversariaux");
            }
            else if (argument == "--named-saves-test")
            {
                _namedSavesTest = true;
                Log("hook de test : noms de sauvegarde, historique et renommage adversariaux");
            }
            else if (argument == "--dynamic-world")
            {
                _dynamicWorld = true;
                Log("chargement dynamique : archive complète, projection autour du joueur");
            }
            else if (argument == "--soak-test")
            {
                _soakTest = true;
                Log("hook de test : longue course avec restaurations répétées");
            }
            else if (argument == "--multi-world-test")
            {
                _multiWorldTest = true;
                Log("hook de test : deux mondes en veille pilotés par le coordinateur hôte");
            }
            else if (argument == "--world-switch-test")
            {
                _worldSwitchTest = true;
                Log("hook de test : parcours joueur F8, création et bascule de mondes");
            }
            else if (argument == "--world-test")
            {
                _worldTest = true;
                Log("hook de test : terrain et gisements");
            }
            else if (argument == "--new-game")
            {
                _newGame = true;
                Log("hook de test : partie neuve, sauvegarde ignorée");
            }
            else if (argument == "--no-saves")
            {
                _noSaves = true;
                Log("hook de test : sauvegardes désactivées");
            }
            else if (argument == "--editor-shot")
            {
                _editorShot = true;
                Log("hook de test : capture du panneau de contenu");
            }
        }

        if (_recoveryBackupArgument is not null
            && (_slotsTest || _checkpointTest || _namedSavesTest || _worldSwitchTest
                || _testamentTest))
            throw new InvalidOperationException(
                "--recovery-backup ne peut pas être combiné avec un hook utilisant une base isolée.");
        if (_checkpointTest && (_resumeTest || _soakTest || _namedSavesTest))
            throw new InvalidOperationException(
                "--checkpoint-test ne peut pas être combiné avec --resume-test, --soak-test ou --named-saves-test.");
        if (_slotsTest && (_checkpointTest || _resumeTest || _soakTest || _namedSavesTest))
            throw new InvalidOperationException(
                "--slots-test ne peut pas être combiné avec un autre hook de session.");
        if (_namedSavesTest && (_resumeTest || _soakTest))
            throw new InvalidOperationException(
                "--named-saves-test ne peut pas être combiné avec --resume-test ou --soak-test.");
        if (_multiWorldTest && (_resumeTest || _soakTest || _checkpointTest
            || _slotsTest || _namedSavesTest || _worldSwitchTest))
            throw new InvalidOperationException(
                "--multi-world-test ne peut pas être combiné avec un autre hook de session.");
        if (_worldSwitchTest && (_resumeTest || _soakTest || _checkpointTest
            || _slotsTest || _namedSavesTest || _multiWorldTest))
            throw new InvalidOperationException(
                "--world-switch-test ne peut pas être combiné avec un autre hook de session.");

        // Diagnostic hooks and benchmarks must never wait for a windowed choice.
        _skipSlotSelection = _newGame || _noSaves || _slotsTest || _namedSavesTest || _viewBenchmark
            || arguments.Any(argument => argument.EndsWith("-test", StringComparison.Ordinal)
                || argument == "--editor-shot");
        _playerWorldsEnabled = _worldSwitchTest || !arguments.Any(argument =>
            argument.EndsWith("-test", StringComparison.Ordinal)
            || argument == "--editor-shot" || argument == "--view-benchmark");
    }
    /// <summary>Subscribes the host log to the domain events.</summary>
    /// <summary>
    /// The store, once the startup has built it. Each step asks for it instead of
    /// reading the field, so the compiler sees what the order of the calls
    /// guarantees, and a reordering fails here rather than three steps later.
    /// </summary>
    private EntityStore RequireStore()
        => _store ?? throw new InvalidOperationException(
            "Le magasin d'entités doit exister avant cette étape du démarrage.");

    /// <summary>
    /// The session, once the startup has built it. Same reason as the store: the
    /// step that reads it should not have to know where it was created.
    /// </summary>
    private SessionCoordinator RequireSession()
        => _session ?? throw new InvalidOperationException(
            "La session doit exister avant cette étape du démarrage.");

    /// <summary>The store every other piece is built on.</summary>
    private void BuildStore() => _store = new EntityStore();

    private void BuildEventLog()
    {
        _events = new DomainEventDispatcher();
        _eventSubscriptions.Add(_events.Subscribe<CharacterBorn>(
            "host.log", 0,
                born =>
                {
                    Log($"naissance : {born.Name}");
                    _heardBirth = true;
                }));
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
        _eventSubscriptions.Add(_events.Subscribe<FamilyAllianceFormed>(
            "host.log", 0, formed => Log($"alliance formée : {formed.Family} ↔ {formed.OtherFamily}")));
        _eventSubscriptions.Add(_events.Subscribe<FamilyAllianceDissolved>(
            "host.log", 0, dissolved => Log($"alliance dissoute : {dissolved.Family} ↔ {dissolved.OtherFamily}")));
        _eventSubscriptions.Add(_events.Subscribe<FamilyConflictDeclared>(
            "host.log", 0, declared => Log($"conflit déclaré : {declared.Family} ↔ {declared.OtherFamily} ({declared.Level})")));
        _eventSubscriptions.Add(_events.Subscribe<FamilyConflictEscalated>(
            "host.log", 0, escalated => Log($"conflit escaladé : {escalated.Family} ↔ {escalated.OtherFamily} ({escalated.PreviousLevel} → {escalated.Level})")));
        _eventSubscriptions.Add(_events.Subscribe<FamilyConflictResolved>(
            "host.log", 0, resolved => Log($"conflit résolu : {resolved.Family} ↔ {resolved.OtherFamily}")));
    }
    private sealed record HostSchedulerComposition(
        SimulationScheduler Scheduler,
        ActivityRuntime? ActivityRuntime);

    /// <summary>The scheduler, the systems the era declares, and the session they run in.</summary>
    /// <summary>
    /// One scheduler with the systems the era declares, on the given store. The
    /// startup builds one, and the resume hook builds a second one on a fresh
    /// store, so the hook proves the real composition and not a copy of it.
    /// </summary>
    /// <param name="restoreCapture">The capture being restored, or null for a
    /// new session. It preserves compatibility with captures that predate the
    /// objective runtime.</param>
    private HostSchedulerComposition BuildScheduler(
        EntityStore store, ComponentCodecRegistry codecs,
        SimulationRandomness randomness, Func<EntityId?> inhabitant,
        DomainEventDispatcher? events = null,
        DynamicRegionStreamer? dynamicRegions = null,
        SessionCapture? restoreCapture = null)
    {
        var eventDispatcher = events ?? _events
            ?? throw new InvalidOperationException("Le dispatcher d'événements doit exister.");
        var scheduler = new SimulationScheduler();
        var registeredStore = dynamicRegions is null
            ? scheduler.Register(new EntityStoreSystem(store, codecs))
            : scheduler.Register(dynamicRegions);
        if (!registeredStore.IsSuccess)
            throw new InvalidOperationException(
                "Enregistrement du système de capture impossible");

        // The era declares its systems in the content document; this
        // switch is the only place a system_id becomes a running system.
        // Keep the needs owner: objective commands must go through this exact
        // instance, not through a second system with independent state. The
        // owner can also be used when an era only declares the objective system.
        var needsSystem = new NeedsSystem(store);
        foreach (var systemId in _eraSystems)
        {
            Result registered;
            switch (systemId)
            {
                case "ai.needs":
                    registered = scheduler.Register(needsSystem);
                    break;
                case "ai.health":
                    registered = scheduler.Register(new HealthSystem(store));
                    break;
                case "ai.wander":
                    registered = scheduler.Register(
                        new WanderSystem(store, randomness,
                            focusProvider: inhabitant,
                            radiusCells: _simulationRadius));
                    break;
                case "ai.aging":
                    registered = scheduler.Register(
                        new AgingSystem(store, _lifespanYears, eventDispatcher));
                    break;
                case "ai.weather":
                    registered = scheduler.Register(
                        new WeatherSystem(store, randomness, eventDispatcher,
                            _daysPerSeason));
                    break;
                case "ai.incidents":
                    registered = scheduler.Register(
                        new IncidentSystem(store, randomness, eventDispatcher,
                            _stormIncidentChance));
                    break;
                case "world.regrowth":
                    registered = scheduler.Register(new RegrowthSystem(store));
                    break;
                default:
                    throw new InvalidOperationException(
                        $"Système inconnu dans l'ère {_eraName} : {systemId}");
            }

            if (!registered.IsSuccess)
                throw new InvalidOperationException(
                    $"Enregistrement du système {systemId} impossible : "
                    + registered.Error?.Code);
        }

        // Content activities are host composition, not a new era system_id.
        // Fresh sessions and captures that already contain this runtime use the
        // default deferred queue. A marked capture that predates it is left
        // unchanged; an unmarked legacy capture keeps the compatibility fallback.
        ActivityRuntime? activityRuntime = null;
        if (ActivityRuntimeComposition.ShouldRegisterForCapture(restoreCapture))
        {
            var catalog = _catalog
                ?? throw new InvalidOperationException("Catalogue de contenus non chargé.");
            activityRuntime = new ActivityRuntime(
                store, catalog, eventDispatcher, randomness: randomness);
            var activityRegistration = scheduler.Register(activityRuntime);
            if (!activityRegistration.IsSuccess)
                throw new InvalidOperationException(
                    "Enregistrement du système activities.runtime impossible : "
                    + activityRegistration.Error?.Code);
        }

        // The objective runtime is host composition, not a new content entry.
        // It is opt-in per entity through NpcObjectiveRuntimeState; registering
        // it here does not add objectives to legacy entities or to the player.
        // A legacy capture may omit this stateless system: the descriptor lets
        // it start without adding any entity component. A versioned capture that
        // predates the system is left untouched instead of being refused or
        // silently upgraded; that restore keeps the system absent.
        if (NpcObjectiveComposition.ShouldRegisterForCapture(restoreCapture))
        {
            var objectiveRegistration = scheduler.Register(new NpcObjectiveSystem(
                store, needsSystem, catalog: _npcHabits,
                focusProvider: inhabitant,
                radiusCells: NpcObjectiveRadiusCells,
                levelProvider: SelectNpcSimulationLevel));
            if (!objectiveRegistration.IsSuccess)
                throw new InvalidOperationException(
                    "Enregistrement du système ai.npc_objectives impossible : "
                    + objectiveRegistration.Error?.Code);
        }

        return new HostSchedulerComposition(scheduler, activityRuntime);
    }

    private async Task BuildSessionAsync(
        EntityStore? store = null,
        SessionCapture? capture = null,
        HostSessionCaptureWriter? sessionWriter = null,
        bool useStartupCapture = true,
        SessionId? sessionId = null)
    {
        _activityRuntime = null;
        store ??= RequireStore();
        // One list, owned by the composition root: it holds every codec the
        // modules ship, because the store refuses to capture a component it
        // cannot encode and takes the whole save with it.
        var codecs = SessionCodecs.Build();
        var selectedCapture = useStartupCapture ? RestorableCapture() : capture;
        if (selectedCapture is null)
        {
            if (_marketLegacyInitialization)
                throw new InvalidOperationException(
                    "L'option --market-legacy-init exige une capture restaurée, pas une partie neuve.");
            MaterializeMarket(store, allowCreate: true);
        }

        var randomness = new SimulationRandomness();
        if (_dynamicWorld)
        {
            _dynamicRegions = new DynamicRegionStreamer(
                store, codecs, focusProvider: () => PlayerFocus(store),
                radiusCells: _simulationRadius,
                asyncOptions: new DynamicRegionAsyncOptions(
                    () => SessionCodecs.Build()));
        }
        var schedulerComposition = BuildScheduler(
            store, codecs, randomness, () => PlayerFocus(store),
            dynamicRegions: _dynamicRegions, restoreCapture: selectedCapture);

        var resolvedSessionId = sessionId ?? selectedCapture?.SessionId ?? SessionId.New();

        // Player worlds always write to slots derived from their own session id.
        // This also moves a legacy default resume onto its dedicated destination
        // without changing the diagnostic hooks, which keep their fixed writers.
        if (useStartupCapture && _playerWorldsEnabled)
            (_writer, _sessionWriter) = CreateWorldWriters(resolvedSessionId);

        _session = new SessionCoordinator(
            resolvedSessionId, schedulerComposition.Scheduler,
            randomness: randomness,
            saveOptions: SaveOptionsForWriter(sessionWriter ?? _sessionWriter));
        _activityRuntime = schedulerComposition.ActivityRuntime;

        if (selectedCapture is null)
        {
            Log("initialisation de la session…");
            var initialized = await _session.InitializeAsync();
            if (!initialized.IsSuccess)
                throw new InvalidOperationException(
                    $"Initialisation impossible : {initialized.Error?.Code} - {initialized.Error?.Message}");
            return;
        }

        Log($"reprise de la session {selectedCapture.SessionId}…");
        var restored = await _session.InitializeRestoredAsync(selectedCapture);
        if (!restored.IsSuccess)
            throw new InvalidOperationException(
                $"Reprise impossible : {restored.Error?.Code} - {restored.Error?.Message}");
        // A capture is restored verbatim unless the caller explicitly requested
        // the legacy market initialization. RestoreState has restored the complete
        // capture into the active store (and the dynamic archive) before the first
        // projection; only at this point may the explicit stock photograph be taken.
        // An era with a market block cannot acquire a fresh demand table merely
        // because an older save lacks one.
        MaterializeMarket(store, allowCreate: false,
            initializeLegacy: _marketLegacyInitialization,
            isComplete: true);
        var migration = NpcObjectiveComposition.MigrateRestoredComponents(
            store, selectedCapture, _catalog?.WorldContent);
        if (migration.IsSuccess && _dynamicRegions is not null)
        {
            migration = NpcObjectiveComposition.MigrateRestoredComponents(
                _dynamicRegions.ArchiveStore, selectedCapture, _catalog?.WorldContent);
        }
        if (migration.IsFailure)
            throw new InvalidOperationException(
                $"Migration SYS-NPC impossible : {migration.Error?.Code} - {migration.Error?.Message}");
        _restored = true;
        _resumeSummary = _resumeSlot == SaveSlotId.Default
            ? "partie reprise"
            : $"partie reprise - slot '{_resumeSlot.Value}'";
    }

    /// <summary>The objective projection never exceeds the validated 12-cell
    /// freeze boundary, and never expands a smaller era radius.</summary>
    private long NpcObjectiveRadiusCells =>
        Math.Min(_simulationRadius, NpcSimulationLevelPolicy.ProjectionRadiusCells);

    /// <summary>Selects the objective cadence inside the existing projection.
    /// The policy is shared with the C# tests; no streaming or presentation LOD
    /// is changed.</summary>
    private static NpcSimulationLevel SelectNpcSimulationLevel(
        WorldPosition focus, WorldPosition position, long radiusCells)
        => NpcSimulationLevelPolicy.Select(focus, position, radiusCells);

    /// <summary>
    /// Resolves the focus from the store owned by this scheduler, never from a
    /// mutable host field that could later belong to another world.
    /// </summary>
    private static EntityId? PlayerFocus(EntityStore store)
    {
        var player = CharacterLookup.Player(store);
        return player.IsSuccess ? player.Value : null;
    }
    /// <summary>The player character: created and given needs, before it is placed.</summary>
    private void CreateInhabitant()
    {
        var store = RequireStore();
        var created = CharacterFactory.Create(
            store, PlayerName, new SimulationInstant(0), isPlayer: true);
        if (!created.IsSuccess)
            throw new InvalidOperationException(
                $"Création du personnage impossible : {created.Error?.Code} - {created.Error?.Message}");
        _habitant = created.Value;

        // Fresh players start with the era's gatherer occupation so deferred
        // harvest activities have a valid production job. This is initialization,
        // not a queued player request; restored players are never retrofitted.
        var catalog = _catalog
            ?? throw new InvalidOperationException("Catalogue de contenus non chargé.");
        var initialJob = ContentId.Parse(GathererJobId);
        var jobEntry = catalog.Get(initialJob);
        if (jobEntry.IsFailure || jobEntry.Value.Category != ContentCategory.Job)
            throw new InvalidOperationException(
                $"Métier initial '{initialJob}' absent ou invalide.");
        var assigned = Jobs.Assign(
            store, _habitant, initialJob, new SimulationInstant(0));
        if (!assigned.IsSuccess)
            throw new InvalidOperationException(
                $"Affectation du métier initial impossible : {assigned.Error?.Code}"
                + $" - {assigned.Error?.Message}");

        var equipped = store.Set(_habitant, Needs.Fresh);
        if (!equipped.IsSuccess)
            throw new InvalidOperationException(
                $"Équipement de l'habitant impossible : {equipped.Error?.Code} - {equipped.Error?.Message}");
    }
    /// <summary>Creates the social world declared by the active document.</summary>
    private void MaterializeSocialWorld()
    {
        var store = RequireStore();
        var catalog = _catalog
            ?? throw new InvalidOperationException("Catalogue de contenus non chargé.");
        var materialized = SocialContentFactory.Materialize(
            store, catalog.WorldContent, _habitant, new SimulationInstant(0),
            definitionVersion: catalog.Version, walkerSpeed: _wanderSpeed);
        if (materialized.IsFailure)
            throw new InvalidOperationException(
                $"Matérialisation des familles impossible : {materialized.Error?.Code}"
                + $" - {materialized.Error?.Message}");

        // SocialContentFactory activates each materialized NPC idempotently.
        // This fresh-world path never retrofits a restored legacy capture.
        Log($"familles sociales : {materialized.Value.Families.Count}, "
            + $"personnages : {materialized.Value.Characters.Count}");
        Log($"objectifs PNJ : {materialized.Value.Characters.Count}, "
            + "niveaux 1/4/60 par proximité");
    }

    /// <summary>The zones of the map: plain, camp, water, and the four borders.</summary>
    private void BuildWorldZones()
    {
        var store = RequireStore();
        var catalog = _catalog;
        if (catalog?.WorldContent is { } world)
        {
            var materialized = WorldContentRegionLoader.MaterializeFresh(
                store, world, catalog.Version);
            if (materialized.IsFailure)
                throw new InvalidOperationException(
                    $"Matérialisation du monde impossible : {materialized.Error?.Code}"
                    + $" - {materialized.Error?.Message}");
            _worldContent = materialized.Value;
            var campId = ContentId.Parse(CampZoneId);
            if (!_worldContent.Zones.TryGetValue(campId, out var materializedCamp))
                throw new InvalidOperationException(
                    "Le contenu monde ne définit pas la zone du camp.");
            _campZone = materializedCamp;
            var campZone = store.Get<Zone>(materializedCamp);
            if (campZone.IsFailure)
                throw new InvalidOperationException(
                    $"Zone du camp illisible : {campZone.Error?.Code}");
            _campBounds = campZone.Value.Bounds;
            Log($"contenu monde : {_worldContent.Zones.Count} zone(s), "
                + $"{_worldContent.Regions.Count} région(s)");
            return;
        }

        // First map: one plain and a camp nested inside it. Zones are
        // engine entities, created through Libert.World, not hard-coded
        // rectangles in the view.
        var plain = Zones.Create(store, "plaine",
            new ZoneBounds(WorldMin, WorldMin, WorldMax, WorldMax),
            terrain: TerrainKind.Plain);
        if (!plain.IsSuccess)
            throw new InvalidOperationException(
                $"Création de la zone impossible : {plain.Error?.Code} - {plain.Error?.Message}");
        _campBounds = new ZoneBounds(10, 10, 40, 40);
        var camp = Zones.Create(store, "camp", _campBounds, plain.Value,
            terrain: TerrainKind.Camp);
        if (!camp.IsSuccess)
            throw new InvalidOperationException(
                $"Création du camp impossible : {camp.Error?.Code} - {camp.Error?.Message}");
        _campZone = camp.Value;

        // Collision zone: the river strip on the east side. Nothing
        // steps into it, neither the player nor the wandering NPCs.
        var water = Zones.Create(store, "eau",
            new ZoneBounds(90, 20, 96, 80), plain.Value,
            blocksMovement: true, terrain: TerrainKind.Water);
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
            var border = Zones.Create(store, name, bounds, plain.Value,
                blocksMovement: true, terrain: TerrainKind.Rock);
            if (!border.IsSuccess)
                throw new InvalidOperationException(
                    $"Création de la bordure impossible ({name}) : "
                    + $"{border.Error?.Code} - {border.Error?.Message}");
        }
    }
    /// <summary>Where the inhabitant stands and what it wears.</summary>
    private void PlaceAndDress()
    {
        var store = RequireStore();
        var placed = store.Set(_habitant, new Location(new WorldPosition(20, 20)));
        if (!placed.IsSuccess)
            throw new InvalidOperationException(
                $"Placement de l'habitant impossible : {placed.Error?.Code} - {placed.Error?.Message}");

        var dressed = Appearances.Set(
            store, _habitant, _outfitFeature, _outfits[0].Id.Value);
        if (!dressed.IsSuccess)
            throw new InvalidOperationException(
                $"Habillage de l'habitant impossible : {dressed.Error?.Code} - {dressed.Error?.Message}");
    }
    /// <summary>The views: map, inhabitants, stone, avatar, and the order they stack in.</summary>
    private void PresentWorld()
    {
        DrawMap();
        if (_restored)
        {
            AdoptRestoredWorld();
        }
        else
        {
            SpawnNpcs();
            SpawnStone();
            SpawnResourceNodes();
        }

        // Zone overlays and NPC squares were added after the player:
        // keep the player on top of them.
        if (_player is not null)
        {
            RemoveChild(_player);
            AddChild(_player);
        }

        ShowPlayer();
        ApplyPlayerAppearance();
        if (_restored)
            BuildAvatar();
        else
            LoadWorkshopAppearance();
        KeepStatusOnTop();
        if (_spriteTest)
            RunSpriteTest();
        Log($"personnage {PlayerName} : identité, tenue {OutfitLabel(CurrentOutfitIndex())} et vues 2D/3D prêtes");
    }
    /// <summary>Loads the shipped prehistoric document and derives every
    /// game constant the host uses from it: era rules, outfit palette and
    /// stone definition. Any refusal stops the startup.</summary>
    private void LoadContentCatalog()
    {
        var selected = ContentEraCatalog.Select(_requestedEra);
        if (selected.IsFailure)
            throw new InvalidOperationException(
                $"Sélection d'ère impossible : {selected.Error?.Code} - {selected.Error?.Message}");
        _eraName = selected.Value.Name;
        _contentDocumentPath = "res://" + selected.Value.DocumentPath;
        if (selected.Value.EraId.Value != EraId)
            throw new InvalidOperationException(
                $"Le document {selected.Value.DocumentPath} ne déclare pas {EraId}.");

        using var file = Godot.FileAccess.Open(
            _contentDocumentPath, Godot.FileAccess.ModeFlags.Read);
        if (file is null)
            throw new InvalidOperationException(
                $"Lecture du contenu impossible ({_contentDocumentPath}, erreur {Godot.FileAccess.GetOpenError()})");

        var loaded = ContentCatalog.Load(file.GetAsText());
        if (loaded.IsFailure)
            throw new InvalidOperationException(
                $"Catalogue de contenus impossible : {loaded.Error?.Code} - {loaded.Error?.Message}");
        ValidateActiveEra(loaded.Value, selected.Value.EraId);
        _catalog = loaded.Value;
        var npcHabits = NpcHabitContentAdapter.FromCatalog(_catalog);
        if (npcHabits.IsFailure)
            throw new InvalidOperationException(
                $"Catalogue d'habitudes PNJ impossible : {npcHabits.Error?.Code} - {npcHabits.Error?.Message}");
        _npcHabits = npcHabits.Value;
        var semantic = ContentSemanticValidator.Validate(_catalog);
        if (semantic.IsFailure)
            throw new InvalidOperationException(
                $"Sémantique du catalogue impossible : {semantic.Error?.Code} - {semantic.Error?.Message}");
        Log($"catalogue {_eraName} : {(loaded.Value.WorldContent is null
            ? "legacy sans bloc world"
            : $"{loaded.Value.WorldContent.Zones.Length} zone(s), "
                + $"{loaded.Value.WorldContent.Regions.Length} région(s), "
                + $"{loaded.Value.WorldContent.Resources.Length} gisement(s)")}");

        var era = RequireEntry(EraId);
        _interactionReach = (long)RequireNumber(era, "interaction_reach_cells");
        _wanderSpeed = (long)RequireNumber(era, "wander_speed_per_second");
        _lifespanYears = (int)RequireNumber(era, "lifespan_years");
        _daysPerSeason = (int)RequireNumber(era, "days_per_season");
        _stormIncidentChance = (double)RequireNumber(era,
            "storm_incident_chance");
        _simulationRadius = (long)RequireNumber(era,
            "simulation_radius_cells");
        _presentationRadiusCells = _simulationRadius;
        _detailRadiusCells = Math.Max(1, _presentationRadiusCells / 2);

        var outfitFeature = RequireEntry(OutfitFeatureId);
        _outfitFeature = outfitFeature.Id;
        foreach (var reference in outfitFeature.References)
            _outfits.Add(RequireEntry(reference));
        _outfits.Sort((left, right) => RequireNumber(left, "order")
            .CompareTo(RequireNumber(right, "order")));

        // The economy and the world-test hooks use the fruit declared by this era;
        // other gathered items (for example neolithic flint) remain independent.
        var fruit = _catalog!.Get(ContentId.Parse(FruitEntryId));
        _fruitId = fruit.IsSuccess ? fruit.Value.Id : (ContentId?)null;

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

        Log($"catalogue de contenus : {_catalog.Count} entrées, ère {_eraName}"
            + $" (portée {_interactionReach}, errance {_wanderSpeed},"
            + $" longévité {_lifespanYears} ans,"
            + $" saisons {_daysPerSeason} j, tenues {_outfits.Count},"
            + $" {_stoneLabel},"
            + $" systèmes {string.Join(", ", _eraSystems)})");
        Log($"portée de simulation : {_simulationRadius} cases"
            + " autour du joueur");
    }
    private static void ValidateActiveEra(ContentCatalog catalog, ContentId expectedEra)
    {
        var eras = catalog.OfCategory(ContentCategory.Era);
        if (eras.Length != 1 || eras[0].Id != expectedEra)
            throw new InvalidOperationException(
                $"Le document doit déclarer exactement l'ère {expectedEra}.");
        foreach (var entry in catalog.Entries)
        {
            if (entry.Era is { } entryEra && entryEra != expectedEra)
                throw new InvalidOperationException(
                    $"Le document mélange les ères : {entry.Id} appartient à {entryEra}.");
        }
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
