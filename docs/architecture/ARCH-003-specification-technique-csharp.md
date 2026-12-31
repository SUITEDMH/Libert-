# ARCH-003 — Spécification technique C# du socle

**Version :** 1.1
**Statut :** Validé
**Documents parents :** ARCH-001 v1.0 et ARCH-002 v1.0  
**Décisions de référence :** ADR-0001, ADR-0002 et ADR-0003  
**Branche de travail :** `docs/arch-003-specification-csharp`

 > Ce document traduit les décisions déjà validées en contrats C# concrets. Il ne les remplace pas. Les éléments marqués « à confirmer par prototype » ne sont pas des décisions acquises.
>
> ARCH-003 a été validé par le porteur du projet le 2026-12-22. Les points explicitement réservés au prototype restent à confirmer par l'implémentation et les tests.

## 1. Objet et périmètre

ARCH-003 fixe les contrats de départ de `Libert.Core` et `Libert.Simulation`, leurs dépendances, les règles de compilation et le plan de vérification.

Inclus :
- identité des entités et identifiants de contenu ;
- erreurs et résultats ;
- temps simulé ;
- événements et dispatcher ;
- contrats et cycle de vie des systèmes ;
- ordonnanceur séquentiel ;
- sources aléatoires contrôlées ;
- structure des projets et tests.

Non inclus :
- règles concrètes de personnages, lignées, géographie, économie ou professions ;
- stockage SQLite et format complet des sauvegardes ;
- calendrier détaillé de chaque univers ;
- intégration Godot et scènes de jeu ;
- parallélisme effectif de systèmes métier ;
- API de modding ou exécution de scripts de contenu.

## 2. Environnement de compilation

| Élément | Règle |
|---|---|
| Langage | C# |
| Framework cible des bibliothèques | `net10.0` |
| SDK | .NET 10 SDK x64 |
| Godot | Godot 4.8 .NET (build officiel 6b1d9928d), projet `godot/` dans l'arbre du dépôt, référençant les bibliothèques du moteur par chemins relatifs |
| Nullable | activé |
| Analyseurs | analyse du compilateur et analyseurs .NET |
| Langue des identifiants | anglais |
| Documentation | français |
| Encodage | UTF-8 |
| Fins de ligne | LF dans Git |

Le SDK .NET 11 déjà présent sur le poste de référence ne doit pas être désinstallé. Le SDK .NET 10 doit être installé côte à côte. La présence d'un SDK ne prouve pas que la compilation a réussi : celle-ci devra être exécutée et enregistrée dans la CI.

`global.json` impose le SDK .NET 10 quand plusieurs SDK sont installés. La CI (`.github/workflows/ci.yml`) compile et teste chaque PR sous Windows et Linux, en Debug et en Release.

Les bibliothèques Core et Simulation ne référencent aucun paquet Godot, SQLite, moteur de rendu ou interface utilisateur.

## 3. Dépendances de projets

### 3.1 Projets du premier socle

```text
Libert.sln
src/
  Libert.Core/
  Libert.Simulation/
tests/
  Libert.Core.Tests/
  Libert.Simulation.Tests/
```

Références autorisées au premier jalon :

```text
Libert.Core                 aucune référence à un projet Libert
Libert.Simulation            -> Libert.Core
Libert.Core.Tests            -> Libert.Core
Libert.Simulation.Tests      -> Libert.Simulation
```

Les tests de Simulation peuvent référencer Core transitivement ; une référence directe ne sera ajoutée que si elle est utile aux tests.

### 3.2 Règles de dépendance

- Core ne dépend d'aucun module métier.
- Simulation dépend de Core, jamais l'inverse.
- Les modules métiers ultérieurs dépendent de Core et utilisent les contrats de Simulation lorsque nécessaire.
- Le point d'entrée Godot compose les services et adaptateurs ; Core et Simulation ne connaissent pas Godot.
- Aucun cycle de références entre projets n'est autorisé.
- Les dépendances NuGet sont minimales, explicites et versionnées.

**Audit du 2026-12-30 :** le graphe des `.csproj` ne contient aucun cycle ; Core n'a aucune référence à un projet Libert et Simulation ne référence que Core. Les assemblies Core et Simulation ne référencent ni GodotSharp, ni Microsoft.Data.Sqlite, ni Libert.Persistence/Libert.Composition. Le test `SimulationClockTests.CoreAndSimulation_DoNotReferencePersistenceOrGodot` verrouille cette frontière ; la revue des interfaces publiques reste un chantier distinct.

## 4. Contrats C# de Core

Les extraits ci-dessous définissent la forme attendue. Ils constituent une spécification de départ, à confirmer par compilation et tests.

### 4.1 Identité

```csharp
namespace Libert.Core.Identity;

public readonly record struct EntityId(Guid Value)
{
    public static EntityId New() => new(Guid.NewGuid());
    public bool IsEmpty => Value == Guid.Empty;
}

public readonly record struct SessionId(Guid Value)
{
    public static SessionId New() => new(Guid.NewGuid());
    public bool IsEmpty => Value == Guid.Empty;
}

public readonly record struct EventId(Guid Value)
{
    public static EventId New() => new(Guid.NewGuid());
    public bool IsEmpty => Value == Guid.Empty;
}
```

Règles :
- un identifiant est créé une seule fois à la naissance de l'entité ou de l'événement ;
- il est persisté puis réutilisé à chaque chargement ;
- un identifiant supprimé n'est jamais recyclé ;
- `Guid.Empty` est invalide pour une identité persistante ;
- les conversions entre identifiants spécialisés sont explicites ;
- la génération aléatoire d'un GUID ne doit pas être confondue avec le hasard de simulation.

Le format de stockage et la stratégie de génération distribuée restent à confirmer par les tests de sérialisation. Il n'est pas nécessaire d'introduire un générateur GUID personnalisé au premier jalon.

### 4.2 Identifiants de contenu

`ContentId` représente une clé technique stable, distincte d'un `EntityId`.

Règles de validation initiales :
- chaîne non vide ;
- minuscules ASCII ;
- segments séparés par des points ;
- caractères autorisés dans un segment : `a-z`, `0-9`, `_` et `-` ;
- aucune espace ni normalisation implicite silencieuse ;
- version du contenu portée séparément par une valeur entière positive ;
- en JSON, la clé est écrite comme un texte, et une clé invalide est refusée à la lecture.

Exemples : `prehistoire.item.flint_knife`, `common.disease.infection`.

Une clé déjà publiée ne doit pas être renommée sans mécanisme de migration ou alias explicite.

### 4.3 Erreurs et résultats

Les erreurs attendues sont retournées comme valeurs. Les exceptions sont réservées aux défaillances inattendues et aux violations de programmation.

```csharp
namespace Libert.Core.Results;

public enum ErrorSeverity
{
    Information,
    Warning,
    Error,
    Critical
}

public sealed record Error(
    string Code,
    string Message,
    ErrorSeverity Severity);

public enum ResultState : byte
{
    Invalid = 0,
    Success = 1,
    Failure = 2
}

public readonly struct Result
{
    public ResultState State { get; }
    public bool IsSuccess => State == ResultState.Success;
    public bool IsFailure => State == ResultState.Failure;
    public Error? Error { get; }

    private Result(ResultState state, Error? error)
        => (State, Error) = (state, error);

    public static Result Success() => new(ResultState.Success, null);

    public static Result Failure(Error error)
        => new(ResultState.Failure,
            error ?? throw new ArgumentNullException(nameof(error)));
}

public readonly struct Result<T>
{
    private readonly T? _value;

    public ResultState State { get; }
    public bool IsSuccess => State == ResultState.Success;
    public bool IsFailure => State == ResultState.Failure;
    public Error? Error { get; }

    private Result(ResultState state, T? value, Error? error)
        => (State, _value, Error) = (state, value, error);

    public static Result<T> Success(T value)
        => new(ResultState.Success, value, null);

    public static Result<T> Failure(Error error)
        => new(ResultState.Failure, default,
            error ?? throw new ArgumentNullException(nameof(error)));

    public T Value =>
        IsSuccess
            ? _value!
            : throw new InvalidOperationException(
                "A failed result has no value.");

    public bool TryGetValue([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)]
        out T value)
    {
        value = _value!;
        return IsSuccess;
    }
}
```

Invariants obligatoires :
- un résultat construit par une fabrique est en état Success ou Failure ;
- un résultat Failure contient une erreur non nulle ;
- un résultat Success ne contient pas d'erreur ;
- l'état par défaut d'une structure est Invalid et doit être détecté comme tel aux frontières ;
- lire `Value` sur un échec ou un résultat invalide est une erreur de programmation ;
- un succès peut contenir `null` uniquement si le type générique et l'appelant l'autorisent explicitement.

Les tests doivent couvrir types valeur, types référence, annotations nullable, état par défaut et erreurs nulles. Si la structure devient trop fragile à l'usage, une classe immuable sera préférée à une abstraction ambiguë.

### 4.4 Temps simulé

L'unité de base est le tick .NET de `TimeSpan` (100 nanosecondes). Ce choix concerne uniquement une durée monotone ; il ne définit pas le calendrier d'un univers.

```csharp
namespace Libert.Core.Time;

public readonly record struct SimulationDuration(long Ticks)
{
    public static SimulationDuration Zero => new(0);
}

public readonly record struct SimulationInstant(long Ticks)
{
    public static SimulationInstant Zero => new(0);

    public static SimulationInstant operator +(
        SimulationInstant instant, SimulationDuration duration)
        => new(checked(instant.Ticks + duration.Ticks));

    public static SimulationDuration operator -(
        SimulationInstant later, SimulationInstant earlier)
        => new(checked(later.Ticks - earlier.Ticks));
}
```

Règles :
- les durées négatives sont interdites dans les opérations d'avancement ;
- un instant ne recule pas pendant une session normale ;
- les additions utilisent l'arithmétique contrôlée (`checked`) ;
- aucun système métier ne lit l'horloge OS pour faire avancer le monde ;
- le calendrier propre à l'univers convertit l'instant monotone en date de monde ;
- les conversions et formats de calendrier ne résident pas dans Core.

Une validation explicite des durées négatives sera ajoutée aux fabriques ou à l'horloge. Les opérateurs bruts ne doivent pas être utilisés comme frontière de validation.

### 4.5 Événements

```csharp
namespace Libert.Core.Messaging;

public interface IDomainEvent
{
    EventId Id { get; }
    int Version { get; }
    SimulationInstant OccurredAt { get; }
    SessionId SessionId { get; }
    Guid CorrelationId { get; }
}
```

Un événement concret est un type immuable, généralement un `sealed record`. Ses données sont des valeurs et identifiants, jamais des références mutables à l'état interne d'un autre module.

Les événements sont des faits passés. Les intentions sont des commandes et ne doivent pas implémenter `IDomainEvent`.

Le dispatcher est synchrone, interne au processus et ne promet pas de persistance transactionnelle ni de livraison après crash.

## 5. Contrats C# de Simulation

### 5.1 Phases et priorités

```csharp
public enum SimulationPhase
{
    CommandCollection = 0,
    CriticalSystems = 1,
    ScheduledSystems = 2,
    InteractionResolution = 3,
    EventPublication = 4,
    PersistenceMarking = 5,
    PresentationSummary = 6
}

public enum SystemPriority
{
    Critical = 0,
    High = 1,
    Normal = 2,
    Low = 3
}
```

L'ordre numérique fait partie du contrat. Un changement d'ordre est une modification d'architecture documentée et testée.

### 5.2 Descripteur

Un `SystemDescriptor` immuable décrit au minimum :
- `Id` stable ;
- version du contrat ;
- phase ;
- priorité ;
- fréquence (chaque tick ou intervalle simulé) ;
- budget indicatif (durée CPU et/ou quantité de travail) ;
- dépendances requises ;
- systèmes incompatibles ;
- condition d'activation ;
- caractère critique ou optionnel.

Le descripteur est validé avant l'enregistrement. Une dépendance manquante ou un cycle bloque l'activation avec une erreur explicite.

### 5.3 Exécution d'un système

Le tick de simulation est synchrone au premier jalon. L'initialisation et l'arrêt peuvent effectuer des opérations asynchrones, mais aucun `await` ne doit être introduit dans le chemin d'exécution logique d'un tick.

```csharp
public interface ISimulationSystem
{
    SystemDescriptor Descriptor { get; }

    ValueTask<Result> InitializeAsync(
        SystemInitializationContext context,
        CancellationToken cancellationToken);

    SystemExecutionResult Execute(in SimulationStepContext context);

    ValueTask StopAsync(CancellationToken cancellationToken);
}
```

`SystemExecutionResult` est un résultat d'exécution de tick, distinct du `Result` métier : il indique notamment succès, travail différé, désactivation demandée ou échec attendu. Les exceptions inattendues sont interceptées par l'ordonnanceur, journalisées et conduisent à la politique d'isolation prévue.

Les contextes exposent seulement les services explicitement autorisés. Ils ne donnent pas un accès global à tous les modules.

Écarts actuels du code : `InitializeAsync` ne reçoit pas encore de contexte, faute de services à exposer, et `StopAsync` renvoie un `Result` pour signaler un nettoyage raté. `StopAsync` est appelée pour chaque système dont l'initialisation a commencé, même si elle a échoué ou a été annulée.

### 5.4 Ordonnanceur

L'ordonnanceur :
1. valide et trie les systèmes à l'initialisation ;
2. vérifie les dépendances et les cycles ;
3. exécute les phases dans l'ordre défini ;
4. exécute les systèmes par priorité, puis par identifiant stable comme départage déterministe ;
5. applique les fréquences et budgets ;
6. reporte uniquement le travail qui a un point de reprise sûr ;
7. mesure les dépassements ;
8. isole les erreurs selon la criticité du système ;
9. ne fait pas progresser le temps lorsque la session est inactive ou en pause.

Une priorité basse ne peut pas être ignorée indéfiniment. La politique d'équité sera testée avec une charge artificielle et devra être mesurable.

### 5.5 Dispatcher d'événements

Le dispatcher :
- enregistre les abonnés avec une priorité et un ordre explicites ;
- refuse ou signale les doubles inscriptions ;
- distribue un événement aux abonnés dans un ordre stable ;
- capture les exceptions d'un abonné, les journalise et applique une politique définie ;
- permet le désabonnement au cycle de vie ;
- n'autorise pas une mutation de l'événement après publication.

La règle exacte de réentrance (publication d'un événement depuis un abonné) doit être fixée avant le prototype du dispatcher : par défaut, la publication imbriquée est interdite et doit être mise en file pour la phase de publication suivante.

### 5.6 Aléatoire contrôlé

Les systèmes reçoivent une interface de génération aléatoire depuis leur contexte ; ils ne créent pas de générateur global et n'utilisent pas directement `System.Random` dans les règles métier.

Chaque flux est identifié par un domaine ou un système et initialisé depuis une graine de session. L'algorithme concret et sa version doivent être explicites si les sauvegardes ou rejeux doivent rester reproductibles entre versions du jeu. La stabilité inter-version n'est pas promise tant que cet algorithme n'est pas figé et testé.

## 6. Cycle de vie

États requis :
`Registered`, `WaitingForDependencies`, `Initializing`, `Active`, `Disabled`, `Faulted`, `Stopping`, `Stopped`.

Règles :
- initialisation dans l'ordre topologique des dépendances ;
- arrêt dans l'ordre inverse ;
- un système ne s'exécute que dans l'état Active ;
- une annulation demandée est distinguée d'une panne ;
- une exception inattendue fait passer le système en Faulted, sauf politique de récupération documentée ;
- aucune reprise automatique aveugle ;
- les transitions sont traçables.

L'ordonnanceur ne doit pas laisser un système partiellement initialisé actif.

## 7. Conventions de code

- Un espace de noms par dossier fonctionnel.
- Un type public principal par fichier.
- Types et méthodes publics documentés lorsque leur usage n'est pas évident.
- Types immuables par défaut pour les identifiants, événements et descripteurs.
- Aucun état statique mutable global.
- Aucun singleton caché.
- Dépendances injectées par constructeur ou contexte explicite.
- Pas de logique métier dans les adaptateurs Godot.
- Pas de réflexion ou chargement de code arbitraire depuis les contenus JSON.
- Les avertissements nullable ne sont pas supprimés globalement.
- Les avertissements du compilateur et analyseurs sont traités avant fusion.
- Les noms publics restent en anglais ; les commentaires explicatifs et documents peuvent être en français.

Configuration commune recommandée dans `Directory.Build.props` :
- `TargetFramework=net10.0` pour les bibliothèques ;
- `Nullable=enable` ;
- `ImplicitUsings=enable` ;
- `LangVersion=latest` sous SDK .NET 10 ;
- avertissements comme erreurs en CI après stabilisation du premier build ;
- détermination explicite des versions des paquets de test.

## 8. Stratégie de tests

Projets de tests séparés pour Core et Simulation. xUnit est proposé comme framework de test initial ; la version du paquet sera verrouillée dans le projet au moment de la création de la solution.

### Core
- identifiants non vides, égalité, sérialisation et stabilité après aller-retour ;
- validation des ContentId ;
- invariants de Result et Result<T>, y compris état par défaut et nullabilité ;
- opérations de temps, overflow et durées négatives ;
- immutabilité et métadonnées d'événements.

### Simulation
- ordre des phases et départage déterministe ;
- validation des dépendances et détection des cycles ;
- fréquence, budget, report de travail et équité ;
- transitions de cycle de vie ;
- annulation et arrêt ;
- isolation d'un système en erreur ;
- ordre des abonnés et réentrance du dispatcher ;
- reproductibilité d'une graine avec algorithme identifié ;
- aucune progression en pause ou session inactive.

### Intégration
Un scénario minimal doit enregistrer deux systèmes dépendants, initialiser, exécuter plusieurs ticks, publier un événement, arrêter dans l'ordre inverse et vérifier la trace obtenue.

Aucun test ne doit nécessiter de démarrer Godot.

## 9. Critères d'acceptation d'ARCH-003

Les critères suivants encadrent la réalisation et la vérification du socle :
1. les projets et références compilent sous .NET 10 ;
2. les contrats de Core sont implémentés sans dépendance Godot ;
3. les tests de résultats et nullabilité passent ;
4. les contrats de temps ne permettent pas de progression négative silencieuse ;
5. le dispatcher respecte l'ordre et la règle de réentrance ;
6. l'ordonnanceur respecte phases, dépendances, fréquences et cycle de vie ;
7. les tests de reproductibilité utilisent un algorithme explicitement versionné ;
8. les tests unitaires et d'intégration passent localement et en CI ;
9. les décisions non tranchées sont consignées, et non supposées.

## 10. Points à confirmer par prototype

- ergonomie finale de `Result<T>` et coût de ses allocations ;
- validation des identifiants et sérialisation ;
- API exacte de `SystemDescriptor`, fréquences et budgets ;
- structure de `SystemExecutionResult` ;
- règle définitive de réentrance du dispatcher ;
- stratégie d'équité de l'ordonnanceur ;
- algorithme et version du générateur pseudo-aléatoire ;
- compatibilité exacte de l'outillage de tests et CI avec .NET 10.

## 11. Suite proposée

À la suite de la validation d'ARCH-003 :
1. créer la solution et les deux bibliothèques ;
2. créer les deux projets de tests ;
3. implémenter les contrats de Core ;
4. implémenter le dispatcher et l'ordonnanceur minimal ;
5. compiler et exécuter les tests ;
6. ouvrir une PR distincte pour le premier socle de code.

La validation d'ARCH-003 ne signifie pas que ces éléments sont déjà implémentés.
