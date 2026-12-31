# ADR-0009 — Activités : ADR et contrats C# minimaux

**Version :** 1.0

**Statut :** Accepté — contrats minimaux validés par le porteur le 2026-12-30 ; branchement runtime et effets différés restent ouverts

**Date :** 2026-12-30

**Dépendances :** ARCH-002, ARCH-003, ARCH-006

**Document parent :** ARCH-002 — Spécification du Core et du système de simulation

**Périmètre :** contrats C# uniquement ; aucun contenu JSON, aucune scène et aucun workflow GitHub

## Contexte

Le hook d'activité existant démontre un parcours spécifique (entrer, agir, quitter) mais ne fournit pas de contrat générique pour une activité pilotée par les documents. La spécification technique contient un exemple indicatif de définition (`id`, `version`, `type`, `mode`, `scene`, `requirements`, `control_profile`, `automatic_mode`, `effects`) et demande des résultats d'action explicites. Cet exemple n'est pas une API finale.

Le choix de cette passe est **ADR + contrats minimaux**. Il ne valide ni une activité jouable, ni un format de contenu, ni un exécuteur runtime.

## Décisions acceptées

### 1. `ActivityDefinition` : identité et version seulement

```csharp
new ActivityDefinition(ContentId id, int version)
```

- `Id` est une clé de contenu stable ; un identifiant vide est refusé.
- `Version` est un entier strictement positif.
- Le nom affiché, la localisation, la scène Godot, les prérequis, le profil de contrôle et les effets ne sont pas inventés dans ce socle.

### 2. `ActivityContext` : entrées immuables d'une invocation

```csharp
new ActivityContext(
    ActivityDefinition definition,
    SessionId sessionId,
    EntityId actor,
    SimulationInstant instant,
    EntityId? target = null)
```

La définition, la session, l'acteur et le temps simulé sont obligatoires. La cible est facultative mais, si elle est fournie, son identifiant ne peut pas être vide. Le temps simulé ne peut pas être négatif. Aucun `Node` Godot n'entre dans ce contrat.

### 3. `ActivityResult` : succès, refus et échec explicites

```csharp
ActivityResult.Completed(IReadOnlyList<IDomainEvent>? events = null)
ActivityResult.Refused(Error error)
ActivityResult.Failed(Error error)
```

`ActivityResultStatus` distingue `Completed`, `Refused` et `Failed` (ainsi qu'un état `Invalid` non initialisé). Un refus ou un échec exige une `Error` ; un résultat terminé ne porte pas d'erreur. Les événements produits sont copiés dans une liste en lecture seule afin qu'un appelant ne modifie pas le résultat après coup.

**Limite volontaire :** les effets différés ne sont ni exécutés ni cachés dans des callbacks. Leur représentation, leur échéance et leur application seront spécifiées avant tout exécuteur runtime. Les événements produits utilisent le contrat `IDomainEvent` existant.

## Non-objectifs de cette passe

- aucun nouveau contenu JSON ou JSON Schema ;
- aucun exécuteur, registre ou système d'activités branché à la simulation ;
- aucun chargement de scène 3D ou transition 2D/3D générique ;
- aucune modification du hook d'activité existant ;
- aucune activation ou modification de workflow GitHub.

Les métadonnées riches de définition, les effets différés, la persistance de l'état d'une activité et l'exécuteur seront traités dans des prototypes et ADR distincts. Ils ne doivent pas être déduits silencieusement de ces trois types.

## Tests et critères de validation

Les tests `Libert.Core.Tests/Activities/ActivityContractTests.cs` couvrent :

1. identifiant et version de définition ;
2. contexte, acteur, cible facultative et temps simulé ;
3. refus des identités vides et du temps négatif ;
4. copie des événements produits ;
5. erreurs obligatoires pour un refus ou un échec.

Le porteur a validé ces signatures et leurs limites le 2026-12-30. La compilation et les tests sans Godot constituent la première gate ; une activité pilotée par les documents ne pourra commencer qu'après une validation séparée de l'exécuteur.
