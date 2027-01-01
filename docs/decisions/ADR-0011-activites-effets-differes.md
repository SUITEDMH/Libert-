# ADR-0011 — Activités : effets différés, contrats minimaux

**Version :** 0.2

**Statut :** Proposé — contrats et tests, sans branchement runtime

**Date :** 2026-12-30

**Dépendances :** ADR-0009, ARCH-002, ARCH-003

**Document parent :** ADR-0009 — activités, contrats C# minimaux

**Périmètre :** contrats C# et tests sans Godot ; prototype local opt-in non validé ; aucun contenu JSON, aucune scène, aucune activation runtime

## Contexte

ADR-0009 impose que les effets différés ne soient ni exécutés ni cachés dans des callbacks avant que leur représentation, leur échéance et leur application soient spécifiées. L'exécuteur opt-in historique ne connaît que les actions immédiates `harvest`, `assign_job` et `add_stock`. Il ne fournit pas à lui seul de file d'effets, d'échéance ou de port d'application.

Le prototype technique de file persistée, de registre explicite et de runtime différé a été publié sur `main` dans `35ad120`. Il n'est référencé ni par le bootstrap Godot ni par un enregistrement de session par défaut : il n'est donc pas un branchement runtime retenu et ne vaut pas validation du socle J06 « Extraction et collecte ». Les brouillons Drive, notamment la famille J06 dont l'origine est `Proposé`, restent des références de cadrage et non des décisions validées.

Ce document définit un socle de données et de services purs. Il ne transforme pas l'exemple indicatif `effects` de la spécification technique en format de contenu implicite.

## Décisions proposées

### 1. Représentation immutable

`DeferredActivityEffect` porte une identité `EventId`, une version positive, le `ActivityContext` d'invocation, une échéance `DueAt`, un `CorrelationId`, un identifiant d'effet `EffectId` et des paramètres textuels immuables.

```csharp
new DeferredActivityEffect(
    EventId id,
    int version,
    ActivityContext context,
    SimulationInstant dueAt,
    Guid correlationId,
    ContentId effectId,
    IReadOnlyDictionary<string, string>? parameters = null)
```

- `Context.Instant` est l'instant de création ; `DueAt` ne peut pas le précéder. Une échéance égale à la création est autorisée, mais ne provoque aucune exécution implicite.
- L'identifiant, la version, la corrélation, le contexte et l'identifiant d'effet doivent être valides. Les paramètres nuls ou omis représentent une liste vide.
- Les clés ne peuvent pas être blanches et les valeurs ne peuvent pas être nulles. Le dictionnaire est copié avec un comparateur ordinal dans un `ImmutableDictionary` ; toute mutation de la source après construction est sans effet.
- Les paramètres sont une charge opaque pour Core. Leur typage et leur validation métier appartiennent au contenu et à l'adaptateur d'application, pas à ce contrat.

### 2. Échéance et sélection déterministe

```csharp
DeferredActivityEffectSchedule.DueAt(context, delay)
    -> Result<SimulationInstant>

DeferredActivityEffectSchedule.GetDue(effects, instant)
    -> Result<ImmutableArray<DeferredActivityEffect>>
```

- Un délai négatif est refusé avec `activity.effect_invalid_delay` ; un débordement de ticks est refusé avec `activity.effect_deadline_overflow`, sans exception échapper à l'appelant du factory.
- Un effet est dû lorsque `instant.Ticks >= DueAt.Ticks`. Un instant de sélection négatif est refusé avec `activity.effect_invalid_instant`.
- `GetDue` refuse une entrée nulle, un identifiant dupliqué (`activity.effect_duplicate_id`) et un instant invalide. Il ne retient que les effets dus et les ordonne par `DueAt`, puis par `EventId`.
- La séquence fournie n'est pas modifiée. La sélection ne publie aucun événement et n'exécute aucun effet. Le prototype local valide l'unicité dans une file et entre les files lors de l'exécution du runtime ; cette règle reste à faire valider comme contrat de persistance.

### 3. Application explicite et annulation

```csharp
public interface IDeferredActivityEffectApplier
{
    ActivityResult Apply(
        DeferredActivityEffect effect,
        SimulationInstant appliedAt,
        CancellationToken cancellationToken);
}

DeferredActivityEffectApplication.Apply(
    effect, appliedAt, applier, cancellationToken = default)
    -> ActivityResult
```

- L'appelant fournit explicitement l'application, l'instant et éventuellement un jeton d'annulation. Core ne stocke ni callback dans l'effet et n'enregistre aucun exécuteur.
- Avant l'échéance, le résultat est `Refused` avec `activity.effect_not_due` et l'applier n'est pas appelé. Un jeton déjà annulé produit `Refused` avec `activity.effect_cancelled`, également sans appel.
- Un instant d'application négatif est refusé avec `activity.effect_invalid_instant`. À ou après l'échéance, le résultat de l'applier est propagé, y compris un refus `content.not_found` pour une référence absente. Core ne résout pas lui-même les contenus et ne fabrique aucun fallback.
- Une exception hors annulation ou un résultat nul devient `Failed` avec `activity.effect_application_failed`. Si l'applier lève `OperationCanceledException` après que le jeton est annulé, le résultat est `Refused` avec `activity.effect_cancelled`.
- L'applier doit être transactionnel : un refus, un échec ou une annulation qu'il retourne ou lève ne doit pas laisser de mutation partielle. Core garantit l'absence d'appel pour les refus anticipés ; la transaction de l'applier est son contrat explicite.
- Les événements produits par l'application restent des `IDomainEvent` déjà survenus ; ils ne sont pas confondus avec les effets planifiés.

## Prototype opt-in publié — état technique non décisionnel

Le prototype publié dans `35ad120` illustre seulement les points suivants ; il n'est pas présenté comme une décision validée :

- `DeferredActivityEffectQueue` est un composant immuable porté par une entité, avec un codec strict `activities.deferred_queue` enregistré dans `SessionCodecs`. Les tests de codec prouvent un round-trip du composant ; des round-trips de session en mémoire et SQLite couvrent aussi la capture/restauration du runtime, sans validation Godot ni humaine.
- `DeferredActivityEffectApplierRegistry` est un registre explicite. Le registre par défaut du prototype connaît uniquement `activity.harvest`, `activity.assign_job` et `activity.add_stock` ; aucun applicateur n'est découvert implicitement.
- `ActivityRuntime` est un `ISimulationSystem` opt-in. `Schedule` écrit la file ; `Execute` lit d'abord les seules files, ne matérialise et ne trie que les effets dus, et retourne sans snapshot lorsque aucun effet n'est dû, afin d'éviter le coût d'une copie complète du store sur les ticks inactifs. Les effets dus sont ensuite appliqués sur une copie detached et le store d'origine n'est validé qu'après la réussite du lot. Un refus métier, un échec ou une annulation abandonne la copie sans modifier les files d'origine. La publication des événements suit le commit et conserve le `CorrelationId` de l'effet.
- `WorldRegionRestore` ajoute les acteurs et cibles des files aux références régionales. `ActivityRuntimeComposition` expose une politique de capture, mais cette politique n'est pas branchée au bootstrap Godot.

Aucun branchement Godot, aucune activation par défaut et aucune exécution Godot ne sont validés par ce prototype. Les round-trips automatisés de session en mémoire et SQLite prouvent la conservation de la file, mais ne valent pas validation humaine du parcours joueur, Windows ou de la CI distante.

## Non-objectifs de ce lot

- aucune validation humaine de la sauvegarde SQLite ou de la reprise Godot complète pour les files ; les tests automatisés ne valent pas validation du parcours joueur ;
- aucun registre automatique et aucun branchement à la simulation ou à Godot validé ;
- aucune activation automatique et aucun contenu JSON nouveau ;
- aucun JSON Schema, aucune nouvelle définition de contenu et aucun changement de format de sauvegarde validé ;
- aucune extension silencieuse des contrats `ActivityDefinition`, `ActivityContext` ou `ActivityResult` d'ADR-0009.

## Tests et validation attendus

Les tests Core couvrent la copie défensive des paramètres, les identités invalides, les échéances avant création et hors plage, les entrées malformées, les doublons, le filtrage et l'ordre des effets dus, l'absence de mutation après refus, la propagation d'une référence absente, l'annulation avant appel, la propagation du résultat et le confinement des exceptions. Les tests Simulation couvrent le codec et la validation de la file. Les tests Composition locaux couvrent le délai nul, le refus métier sans mutation, l'applicateur absent, le rollback d'un lot, la capture/restauration du composant de file, les round-trips de session en mémoire et SQLite du runtime et les références régionales.

Sur l'arbre de travail local du 2026-12-30, les suites complètes donnent **1 914/1 914 tests en Debug et en Release** ; les builds Release de la solution et de `Libert.Host` sont à **0 avertissement/0 erreur**. Ces mesures incluent le prototype publié dans `35ad120` et les round-trips de session en mémoire et SQLite ; elles ne valident ni J06, ni l'exécution Godot, ni le parcours humain Windows, ni la CI distante.

Le statut reste `Proposé` jusqu'à la validation du porteur du contrat complet et jusqu'à une décision explicite sur tout branchement runtime. Les tests verts ne vaudront ni validation Windows ni activation runtime.
