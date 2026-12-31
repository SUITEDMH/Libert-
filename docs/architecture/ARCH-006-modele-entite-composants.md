# ARCH-006 — Modèle d'entité et de composants du monde

**Version :** 1.1  
**Statut :** Validé pour réalisation  
**Dépendances :** ARCH-001, ARCH-002, ARCH-005  
**Document parent :** ARCH-001 — Architecture générale  
**Décisions techniques applicables :** ADR-0006  
**Branche de travail :** `docs/arch-006-entity-model`

> Socle d'entités partagé par les modules de domaine (World, Characters, Economy, Society). Validé par le porteur du projet le 2026-12-23 (décisions de la section 7, consignées en ADR-0006). Ce document ne détaille ni le modèle d'identité, de personnage et de lignée (document dédié à venir), ni le système de contenus.

## 1. Objectifs

- Offrir un modèle d'entité commun, déterministe et sauvegardable à tous les modules de domaine.
- Respecter le principe « les modules possèdent leurs données » (ARCH-001, §2, principe 2) : le socle stocke, les modules interprètent.
- Préparer la sauvegarde des identifiants et versions de contenus (feuille de route, Phase B) en reliant chaque entité à sa définition, sans bloquer le premier incrément dessus.
- S'appuyer sur l'aléatoire contrôlé (SES-007) pour des identifiants reproductibles.
- Rester compatible avec la capture et la restauration d'état des systèmes (SES-006).

## 2. Concepts

### 2.1 Entité

Une **entité** est une instance runtime d'un objet du monde dans une session : personnage, bâtiment, ressource, animal, tas d'outils…

- Chaque entité porte un `EntityId` (GUID, déjà présent dans `Libert.Core.Identity`, doté de `EntityId.New()` et de tests).
- L'`EntityId` est stable, persisté avec la sauvegarde et jamais réutilisé après suppression (ARCH-001, §16).
- Une entité n'existe que dans le contexte d'une session ; l'appartenance à un univers et à une époque sera portée par le contexte de session, pas par l'identifiant lui-même.

### 2.2 Définition et instance

Une entité **référence une définition de contenu** et **porte un état évolutif** :

- la définition (métier de pierre, lance en silex, hutte…) décrit les attributs initiaux et est fournie par le système de contenus à venir (JSON versionné, ARCH-001, §11) ;
- l'instance porte ce qui change en jeu : santé, usure, propriétaire, contenu d'un sac.

Proposition : l'entité conserve `DefinitionId` (`ContentId`, nullable au premier incrément) et `DefinitionVersion` (entier). Ces deux champs sont le futur point d'application de la sauvegarde « identifiants et versions de contenus » : la capture d'une session pourra alors lister les définitions référencées et refuser un rechargement sans le bon jeu de contenus.

### 2.3 Composants

Un **composant** est un bloc de données typées rattaché à une entité, groupé par préoccupation :

- chaque module est **propriétaire de ses types de composants** (ex. `PositionComponent` pour World, `HealthComponent` pour Characters, `StockComponent` pour Economy) ;
- seul le module propriétaire crée, modifie et interprète ses composants ; les autres modules lisent via des contrats ou réagissent à des événements (ARCH-001, §6) ;
- un composant contient des données et des invariants minimaux, jamais de règles métier ni d'appel vers un autre module.

## 3. Contrats proposés

Esquisse C# (noms susceptibles d'évoluer en validation) :

```csharp
// Le store est un registre générique : il ignore le sens des composants.
public sealed class EntityStore
{
    EntityStore(Func<EntityId>? idFactory = null);   // défaut : EntityId.New()

    Result<EntityId> Create(ContentId? definitionId = null, int definitionVersion = 0);
    Result Remove(EntityId id);
    bool Contains(EntityId id);
    int Count { get; }
    Result<EntityInfo> GetEntity(EntityId id);       // id + définition référencée

    Result Add<TComponent>(EntityId id, TComponent component) where TComponent : IEntityComponent;
    Result Set<TComponent>(EntityId id, TComponent component) where TComponent : IEntityComponent;
    Result<TComponent> Get<TComponent>(EntityId id) where TComponent : IEntityComponent;
    Result RemoveComponent<TComponent>(EntityId id) where TComponent : IEntityComponent;

    ImmutableArray<EntityId> With<TComponent>() where TComponent : IEntityComponent;
}

// Marqueur : un type devient composant en implémentant cette interface.
public interface IEntityComponent;

// Métadonnées lisibles d'une entité (référence de définition future).
public readonly record struct EntityInfo(EntityId Id, ContentId? DefinitionId, int DefinitionVersion);
```

`Get<TComponent>` est strict : un composant absent est un échec explicite (`entity.component_missing`), jamais une valeur par défaut ambiguë — un composant valeur peut légitimement valoir zéro. L'ordre de `With<TComponent>()` suit l'ordre de création des entités, stable d'une exécution à l'autre.

Règles du socle, indépendantes du domaine :

| Règle | Code d'erreur |
|---|---|
| Entité inconnue ou déjà supprimée | `entity.unknown` |
| Composant absent | `entity.component_missing` |
| Composant déjà présent lors d'un `Add` | `entity.component_exists` |
| Création refusée (identifiant vide, version sans définition, composant nul) | `entity.invalid_state` |
| Identifiant dupliqué fourni par la fabrique d'identifiants | `entity.duplicate_id` |

Les codes suivent la convention `domaine.sujet` déjà utilisée (`scheduler.*`, `session.*`).

## 4. Déterminisme

- L'ordre de création et de traitement des entités suit l'ordonnanceur déterministe (phase → priorité → identifiant, ARCH-002) : deux exécutions d'un même tick produisent le même état.
- **Identifiants (décision, section 7) :** le store accepte une fabrique `Func<EntityId>`. Par défaut, `EntityId.New()` (simple, non reproductible — outils et tests). Pour la simulation, `SimulationRandomness.CreateEntityIdFactory()` tire les identifiants du flux dédié `entities` : une session restaurée continue la même suite d'identifiants et un rejeu depuis la même graine reproduit les mêmes entités.
- Les contrats échangés entre modules restent des données stables, pas des références à des objets internes mutables (ARCH-001, §6.4).

## 5. Sauvegarde et restauration

- **Principe :** l'état des entités vit chez le système de simulation qui les possède. La capture suit le mécanisme SES-006 (`IStatefulSimulationSystem`) : chaque système sérialise ses propres entités et composants selon son propre contrat. Le store générique n'impose pas un format de sauvegarde unique à tous les modules. Depuis SES-022, `EntityStoreSystem` découpe la capture en copie brute sous le lock (`CaptureRawState`) puis encodage hors lock (`EncodeState`).
- **Immutabilité obligatoire (règle SES-022) :** un composant est une valeur immutable (`readonly record struct` ou `record` dont le contenu l'est, typiquement `ImmutableArray<T>`). La capture copie les valeurs sous le lock puis les encode en tâche de fond : un composant mutable serait lu pendant que la simulation le modifie. Tous les composants existants respectent la règle (vérifié en SES-022) ; tout nouveau composant doit la respecter.
- La sérialisation des composants suit le même esprit que les états de systèmes : un contrat par module propriétaire, strict à la lecture (champs manquants, champs d'enveloppe inconnus à la racine, sur l'entité ou sur le composant, types inconnus et doublons refusés), versionné. Un refus de lecture ne modifie jamais le store.
- Le champ `Randomness` de la capture (SES-007) s'étendra naturellement : les identifiants tirés du flux `entities` y sont déjà repris à la restauration.
- La capture des `DefinitionId` + `DefinitionVersion` référencés constituera un incrément distinct, indexé par le futur catalogue de contenus.

## 6. Périmètre du premier incrément (code + tests)

1. Vérifier l'état existant d'`EntityId` (déjà présent et testé) et le compléter si besoin.
2. `EntityStore` : création, suppression, ajout/lecture/remplacement/suppression de composants, requête `With<TComponent>()`.
3. Invariants : pas d'identifiant dupliqué ; suppression d'une entité nettoie tous ses composants ; suppression d'un composant n'affecte pas les autres.
4. Allocation déterministe des identifiants via le registre d'aléatoire de session (flux `entities`), testée par reprise exacte sauvegarde → restauration.
5. Tests unitaires dans `Libert.Core.Tests` (ou projet dédié, cf. question 1), sans dépendance vers Simulation ni Godot.

Hors périmètre de cet incrément : le modèle de personnage et de lignée, les relations entre entités, la persistance des composants, le catalogue de contenus.

## 7. Décisions validées (2026-12-23)

Le porteur du projet a validé les propositions de la version 0.1 ; elles deviennent des décisions :

1. **Emplacement physique :** `Libert.Core`, sous-espace `Libert.Core.Entities` — tous les modules dépendent déjà de Core ; extraction d'un projet dédié plus tard si une frontière le justifie (ARCH-001, §5).
2. **Allocation des identifiants :** fabrique injectée `Func<EntityId>` ; en simulation, flux `entities` du registre SES-007 via `SimulationRandomness.CreateEntityIdFactory()` (déterminisme et reprise exacte). `EntityId.New()` reste la fabrique par défaut hors simulation.
3. **Propriétaire du store en session :** un système de simulation dédié qui capture son propre état, pour hériter de la capture/restauration SES-006 sans nouveau format global.
4. **Sérialisation des composants :** contrat par module propriétaire, strict à la lecture et versionné, sur le modèle des états de systèmes.
5. **Ordre des documents :** ce socle est validé avant le modèle d'identité, de personnage, de lignée et de relations, qui s'appuiera dessus.

## 8. Critères de suivi

- Brouillon validé par le porteur du projet. ✅ (2026-12-23, ADR-0006)
- Premier incrément implémenté avec tests verts en Release et Debug.
- Les questions de la section 7 sont tranchées et consignées (éventuellement en ADR). ✅ (section 7)
- La suite attaque le modèle d'identité, de personnage, de lignée et de relations (feuille de route, Phase 1), puis les besoins et états physiologiques (Phase C).

## 9. Suite de réalisation

1. Validation du présent brouillon.
2. Implémentation du premier incrément (section 6) sur une branche `feature/*`, tests verts, revue humaine avant fusion.
3. Rédaction du document d'identité, de personnage, de lignée et de relations.
4. Premiers systèmes de domaine (personnages, carte) qui possèderont leurs entités et leurs composants.
