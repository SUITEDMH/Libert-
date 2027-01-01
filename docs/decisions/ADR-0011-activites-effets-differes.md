# ADR-0011 — Activités : effets différés, contrats minimaux

**Version :** 0.1

**Statut :** Proposé — contrats et tests, sans branchement runtime

**Date :** 2026-12-30

**Dépendances :** ADR-0009, ARCH-002, ARCH-003

**Document parent :** ADR-0009 — activités, contrats C# minimaux

**Périmètre :** contrats C# et tests sans Godot ; aucun contenu JSON, aucune scène, aucune activation runtime

## Contexte

ADR-0009 impose que les effets différés ne soient ni exécutés ni cachés dans des callbacks avant que leur représentation, leur échéance et leur application soient spécifiées. L'exécuteur opt-in actuel ne connaît que les actions immédiates `harvest`, `assign_job` et `add_stock`. Il ne fournit ni file d'effets, ni échéance, ni port d'application.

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
- La séquence fournie n'est pas modifiée. La sélection ne publie aucun événement et n'exécute aucun effet. L'unicité dans une file persistée ou un registre reste à définir avec ces chantiers ultérieurs ; ce socle ne les crée pas.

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

## Non-objectifs de ce lot

- aucune file persistée, aucun registre automatique et aucune reprise d'effets ;
- aucun branchement à la simulation ou à Godot, aucune activation automatique ;
- aucun JSON Schema, aucune nouvelle définition de contenu et aucun codec ;
- aucune extension silencieuse des contrats `ActivityDefinition`, `ActivityContext` ou `ActivityResult` d'ADR-0009.

## Tests et validation attendus

Les tests Core couvrent la copie défensive des paramètres, les identités invalides, les échéances avant création et hors plage, les entrées malformées, les doublons, le filtrage et l'ordre des effets dus, l'absence de mutation après refus, la propagation d'une référence absente, l'annulation avant appel, la propagation du résultat et le confinement des exceptions. Les campagnes adversariales vérifieront aussi l'absence d'exécution implicite et le déterminisme de l'ordre.

Le statut reste `Proposé` jusqu'à la validation du porteur du contrat complet. Les tests verts ne vaudront ni validation Windows ni activation runtime.
