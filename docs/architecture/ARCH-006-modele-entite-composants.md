# ARCH-006 — Modèle d'entité et de composants du monde

**Version :** 0.1  
**Statut :** Brouillon à valider  
**Dépendances :** ARCH-001, ARCH-002, ARCH-005  
**Document parent :** ARCH-001 — Architecture générale  
**Branche de travail :** `docs/arch-006-entity-model`

> Ce document propose le socle d'entités partagé par les modules de domaine (World, Characters, Economy, Society). Il ne détaille ni le modèle d'identité, de personnage et de lignée (document dédié à venir), ni le système de contenus. Toute implémentation attend la validation du présent brouillon par le porteur du projet.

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
    Result<EntityId> Create(ContentId? definitionId, int definitionVersion);
    Result Remove(EntityId id);
    bool Contains(EntityId id);

    Result Add<TComponent>(EntityId id, TComponent component) where TComponent : IEntityComponent;
    Result Set<TComponent>(EntityId id, TComponent component) where TComponent : IEntityComponent;
    Result<TComponent?> Get<TComponent>(EntityId id) where TComponent : IEntityComponent;
    Result RemoveComponent<TComponent>(EntityId id) where TComponent : IEntityComponent;

    ImmutableArray<EntityId> With<TComponent>() where TComponent : IEntityComponent;
}

// Marqueur : un type devient composant en implémentant cette interface.
public interface IEntityComponent;
```

Règles du socle, indépendantes du domaine :

| Règle | Code d'erreur proposé |
|---|---|
| Entité inconnue ou déjà supprimée | `entity.unknown` |
| Composant absent | `entity.component_missing` |
| Composant déjà présent lors d'un `Add` | `entity.component_exists` |
| Création refusée (store non initialisé, etc.) | `entity.invalid_state` |

Les codes suivent la convention `domaine.sujet` déjà utilisée (`scheduler.*`, `session.*`).

## 4. Déterminisme

- L'ordre de création et de traitement des entités suit l'ordonnanceur déterministe (phase → priorité → identifiant, ARCH-002) : deux exécutions d'un même tick produisent le même état.
- **Proposition pour les identifiants :** `EntityId.New()` tirerait son GUID du flux d'aléatoire de session (registre SES-007, flux nommé `entities`) plutôt que d'un générateur système. Une session restaurée continue alors la même suite d'identifiants ; une rejeu depuis la même graine reproduit les mêmes entités. L'alternative — `Guid.NewGuid()` classique — est plus simple mais casse la reproductibilité.
- Les contrats échangés entre modules restent des données stables, pas des références à des objets internes mutables (ARCH-001, §6.4).

## 5. Sauvegarde et restauration

- **Principe :** l'état des entités vit chez le système de simulation qui les possède. La capture suit le mécanisme SES-006 (`IStatefulSimulationSystem.CaptureState`) : chaque système sérialise ses propres entités et composants selon son propre contrat. Le store générique n'impose pas un format de sauvegarde unique à tous les modules.
- La sérialisation des composants suit le même esprit que les états de systèmes : un contrat par module propriétaire, strict à la lecture (champs manquants, types inconnus et doublons refusés), versionné.
- Le champ `Randomness` de la capture (SES-007) s'étendra naturellement : les identifiants tirés du flux `entities` y sont déjà repris à la restauration.
- La capture des `DefinitionId` + `DefinitionVersion` référencés constituera un incrément distinct, indexé par le futur catalogue de contenus.

## 6. Périmètre du premier incrément (code + tests)

1. Vérifier l'état existant d'`EntityId` (déjà présent et testé) et le compléter si besoin.
2. `EntityStore` : création, suppression, ajout/lecture/remplacement/suppression de composants, requête `With<TComponent>()`.
3. Invariants : pas d'identifiant dupliqué ; suppression d'une entité nettoie tous ses composants ; suppression d'un composant n'affecte pas les autres.
4. Allocation déterministe des identifiants via le registre d'aléatoire de session (flux `entities`), testée par reprise exacte sauvegarde → restauration.
5. Tests unitaires dans `Libert.Core.Tests` (ou projet dédié, cf. question 1), sans dépendance vers Simulation ni Godot.

Hors périmètre de cet incrément : le modèle de personnage et de lignée, les relations entre entités, la persistance des composants, le catalogue de contenus.

## 7. Questions ouvertes à valider

1. **Emplacement physique :** démarrer dans `Libert.Core` (sous-espace `Libert.Core.Entities`), tous les modules dépendant déjà de Core, ou créer dès maintenant un projet dédié (ARCH-001, §5.1 prévoit `Libert.World` et `Libert.Characters` — mais aucun n'est le propriétaire naturel du socle générique) ? *Proposition : Core, extraction plus tard si une frontière l'exige.*
2. **Allocation des identifiants :** flux `entities` du registre SES-007 (déterministe, reproductible) ou `Guid.NewGuid()` (plus simple, non reproductible) ? *Proposition : flux `entities`.*
3. **Propriétaire du store en session :** un système de simulation dédié qui capture son propre état, ou un service applicatif hors ticks ? *Proposition : système dédié, pour hériter gratuitement de SES-006.*
4. **Stratégie de sérialisation des composants :** contrat par module propriétaire (comme les états de systèmes) ou format générique unique ? *Proposition : contrat par module.*
5. **Ordre des documents :** valider ce socle avant de rédiger le modèle d'identité, de personnage et de lignée, ou les traiter ensemble ?

## 8. Critères de suivi

- Brouillon validé par le porteur du projet.
- Premier incrément implémenté avec tests verts en Release et Debug.
- Les questions de la section 7 sont tranchées et consignées (éventuellement en ADR).
- La suite attaque le modèle d'identité, de personnage, de lignée et de relations (feuille de route, Phase 1), puis les besoins et états physiologiques (Phase C).

## 9. Suite de réalisation

1. Validation du présent brouillon.
2. Implémentation du premier incrément (section 6) sur une branche `feature/*`, tests verts, revue humaine avant fusion.
3. Rédaction du document d'identité, de personnage, de lignée et de relations.
4. Premiers systèmes de domaine (personnages, carte) qui possèderont leurs entités et leurs composants.
