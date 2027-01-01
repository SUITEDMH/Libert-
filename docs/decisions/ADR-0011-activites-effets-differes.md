# ADR-0011 — Activités : effets différés, contrats minimaux

**Version :** 2.0

**Statut :** Accepté pour le socle initial ; complément de routage fruit et matrice de reprise soumis à validation, non validé humainement

**Date :** 2026-12-30

**Dépendances :** ADR-0009, ARCH-002, ARCH-003

**Document parent :** ADR-0009 — activités, contrats C# minimaux

**Périmètre :** contrats C#, file persistée, registre explicite, runtime différé et activation Godot par défaut pour `harvest`, `assign_job` et `add_stock` ; contenu de préhistoire et délai d’une seconde simulée ; la touche E reste directe pour les autres ressources et les sessions legacy, tandis que le fruit validé peut être routé vers la file. Le complément de routage fruit et sa matrice de reprise ne constituent pas une validation humaine, Windows, CI distante ou J06 complète.

## Contexte

ADR-0009 impose que les effets différés ne soient ni exécutés ni cachés dans des callbacks avant que leur représentation, leur échéance et leur application soient spécifiées. L'exécuteur historique ne connaît que les actions immédiates `harvest`, `assign_job` et `add_stock`. Il ne fournit pas à lui seul de file d'effets, d'échéance ou de port d'application.

Le prototype technique de file persistée, de registre explicite et de runtime différé a été publié sur `main` dans `35ad120`. La décision initiale active ce socle dans la composition Godot : `BuildScheduler` enregistre `ActivityRuntime` pour les sessions neuves et les captures compatibles, et `ScheduleActivity` planifie une demande du joueur courant avec `ActivityRuntimeComposition.DefaultDelay`, soit une seconde simulée. Le chemin direct `TryInteract → TryHarvest → Harvesting.Take` reste conservé pour les autres ressources et les sessions legacy. Le complément local décrit plus bas route seulement un fruit dont le contrat d’activité est valide vers la file ; un contrat fruit existant mais invalide ne peut plus retomber silencieusement sur `Harvesting.Take`.

Le document de préhistoire ajoute les activités `prehistoire.activity.assign_gatherer`, `prehistoire.activity.harvest_fruit` et `prehistoire.activity.add_fruit`. Le joueur neuf reçoit le métier de l'ère (`prehistoire.job.gatherer` pour la préhistoire) pour rendre la récolte différée valide ; les joueurs restaurés ne sont pas rétrofitted. Les brouillons Drive, notamment la famille J06 dont l'origine reste `Proposé`, demeurent des références de cadrage et non une validation J06.

Ce document définit un socle de données et de services purs. Il ne transforme pas l'exemple indicatif `effects` de la spécification technique en format de contenu implicite.

## Décisions validées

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
- La séquence fournie n'est pas modifiée. La sélection ne publie aucun événement et n'exécute aucun effet. L'unicité dans une file et entre les files est validée lors de l'exécution du runtime et conservée comme contrat de persistance par la présente ADR.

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

## Complément local — routage E du fruit (prototype)

Le changement de portée par rapport à la version 1.0 est soumis à validation technique ; il ne vaut pas validation du porteur. Le routeur `GetDeferredFruitHarvestRoute` distingue trois issues :

- **Direct** : la cible n’est pas le fruit courant, l’activité `harvest_fruit` est absente, ou le runtime est absent pour une activité valide (compatibilité legacy). Les autres ressources, notamment le silex, et la pierre conservent leurs chemins existants.
- **Différé** : la cible est un gisement du fruit courant, l’activité existe et est un `harvest` de ce fruit de quantité 1, le runtime est présent et le joueur possède le métier de production correspondant. `ScheduleActivity` planifie alors l’effet avec le délai d’une seconde simulée.
- **Refusé** : l’activité fruit existe mais son contrat est illisible ou incompatible (quelle que soit la présence du runtime), ou un runtime moderne ne trouve pas le métier de production requis. La pression E est consommée avec une notice et un journal ; elle ne planifie rien et n’appelle pas `Harvesting.Take`.

Un échec de `ScheduleActivity` est également consommé sans repli direct. L’indice E affiche « planifier la récolte » uniquement pour le cas différé valide. Aucun demi-cercle, aucune fenêtre contextuelle et aucune mécanique d’action différée générale ne sont ajoutés.

## Prototype et activation Godot — état technique

Le socle publié dans `35ad120` est maintenant relié à la composition hôte dans les points suivants :

- `DeferredActivityEffectQueue` est un composant immuable porté par une entité, avec un codec strict `activities.deferred_queue` enregistré dans `SessionCodecs`. Les tests de codec prouvent un round-trip du composant ; des round-trips de session en mémoire et SQLite couvrent aussi la capture/restauration du runtime, sans validation Godot ni humaine.
- `DeferredActivityEffectApplierRegistry` est un registre explicite. Le registre par défaut connaît uniquement `activity.harvest`, `activity.assign_job` et `activity.add_stock` ; aucun applicateur n'est découvert implicitement.
- `ActivityRuntime` est un `ISimulationSystem` enregistré par `BuildScheduler` pour les sessions neuves et les captures compatibles. `ScheduleActivity` utilise le joueur, la session et l'instant courants de l'hôte, puis `Schedule` avec une durée d'une seconde simulée. Même un délai nul ne provoque pas d'exécution inline ; l'application reste un travail du scheduler.
- `ActivityRuntimeComposition.ShouldRegisterForCapture` conserve les captures modernes qui omettent volontairement le runtime et permet le fallback des captures legacy non marquées. L'instance du runtime suit le monde actif, y compris lors d'un changement de monde.
- `ActivityRuntime.Execute` lit d'abord les seules files, ne matérialise et ne trie que les effets dus, et retourne sans snapshot lorsque aucun effet n'est dû, afin d'éviter le coût d'une copie complète du store sur les ticks inactifs. Les effets dus sont ensuite appliqués sur une copie detached et le store d'origine n'est validé qu'après la réussite du lot. Un refus métier, un échec ou une annulation abandonne la copie sans modifier les files d'origine. La publication des événements suit le commit et conserve le `CorrelationId` de l'effet.
- `WorldRegionRestore` ajoute les acteurs et cibles des files aux références régionales. La politique de capture et le délai par défaut sont désormais branchés au bootstrap Godot.

Le câblage et les tests automatisés ne prouvent pas l'exécution Godot complète. Les round-trips de session en mémoire et SQLite prouvent la conservation de la file, mais ne valent pas validation humaine du parcours joueur, Windows ou de la CI distante.

## Non-objectifs de ce lot

- aucune validation humaine du parcours joueur, de la reprise Godot complète ou de la sauvegarde SQLite via Godot ; les tests automatisés ne valent pas validation du parcours joueur ;
- aucune validation Windows ou CI distante pour ce câblage ;
- J06 « Extraction et collecte » reste ouverte et la famille Drive J06 reste `Proposé` ; cette passe ne la présente pas comme terminée ;
- aucun registre automatique ou découverte implicite d'applicateurs, aucun JSON Schema et aucun changement de format de sauvegarde validé ;
- aucune extension silencieuse des contrats `ActivityDefinition`, `ActivityContext` ou `ActivityResult` d'ADR-0009.

## Tests et validation

Les tests Core couvrent la copie défensive des paramètres, les identités invalides, les échéances avant création et hors plage, les entrées malformées, les doublons, le filtrage et l'ordre des effets dus, l'absence de mutation après refus, la propagation d'une référence absente, l'annulation avant appel, la propagation du résultat et le confinement des exceptions. Les tests Simulation couvrent le codec et la validation de la file. Les tests Composition locaux couvrent le délai nul, le refus métier sans mutation, l'applicateur absent, le rollback d'un lot, la capture/restauration du composant de file, les round-trips de session en mémoire et SQLite du runtime et les références régionales. Cette passe ajoute la preuve du délai d'une seconde simulée pour `assign_job` et `add_stock`, ainsi que la validation des trois entrées de préhistoire.

Pour le complément local du 2026-12-30, les builds Debug et Release de la solution .NET racine et de `Libert.Host` sont à **0 avertissement/0 erreur**, et les **1 917/1 917 tests .NET passent en Debug comme en Release** (Composition : **279/279** dans chaque configuration). Les hooks Godot headless donnent **22/22** pour `--deferred-activity-test`, **5/5** pour `--activity-test`, **23/23** pour `--world-test`, **3/3** pour `--resume-test` et `--carried-resume-test` ; `--checkpoint-test` sort avec le code 0 après les contrôles de slots, de métier et de runtime présent/absent. Les variantes `--dynamic-world` de reprise et checkpoint sortent aussi avec le code 0. La campagne `HookCampaign` complète donne **17/17 hooks verts**. Les tests négatifs prouvent qu’une activité fruit déclarée mais incompatible, l’absence de métier dans une session moderne et un échec de file sont refusés sans écriture directe ; le repli legacy direct sans runtime est également couvert.

La CI distante n’est pas rejouée dans cette passe. Ces builds, tests et hooks ne valent pas validation humaine du parcours joueur, Windows ou J06 complète. Le socle initial demeure `Accepté` ; le routage fruit et la matrice de reprise restent soumis à validation humaine, Windows et CI distante. Aucun run CI distant n’est revendiqué dans cette passe.
