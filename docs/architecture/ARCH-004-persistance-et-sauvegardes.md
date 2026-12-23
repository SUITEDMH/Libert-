# ARCH-004 — Persistance et sauvegardes

**Version :** 0.2  
**Statut :** Brouillon / prototype en cours  
**Dépendances :** ARCH-001, ARCH-002 et ARCH-003  
**Branche de travail :** `feature/engine-foundation`

> Ce document décrit le premier incrément technique de persistance. Il ne prétend pas définir le format final de sauvegarde de tous les domaines du jeu. Les choix seront confirmés par compilation, tests, essais de reprise et validation de l'architecture.

## 1. Objectifs

- Conserver localement l'état sérialisé d'une session.
- Garantir qu'une sauvegarde est écrite entièrement ou pas du tout, et qu'elle n'en remplace jamais une autre (ARCH-001 §12).
- Ne jamais bloquer le jeu pendant une sauvegarde.
- Identifier explicitement les versions du schéma SQLite et du format de sauvegarde.
- Refuser les versions inconnues plutôt que de les interpréter silencieusement.
- Garder Core et Simulation indépendants de SQLite.
- Permettre des tests sans démarrer Godot.

Hors périmètre du premier incrément : sauvegarde incrémentale, journal d'événements complet, compression, chiffrement, synchronisation cloud, gestion des emplacements par le joueur (nom, suppression), restauration de sauvegardes métier complètes et migration automatique des payloads de contenu.

## 2. Découpage des projets

```text
Libert.Core
    ↑
Libert.Persistence  -> Microsoft.Data.Sqlite
    ↑
Libert.Composition -> Libert.Simulation, Libert.Persistence
    ↑
Libert.Composition.Tests
```

- `Libert.Core` ne référence aucune bibliothèque de stockage.
- `Libert.Persistence` référence Core et implémente l'adaptateur SQLite.
- `Libert.Simulation` ne dépend pas de Persistence.
- Le point de composition (`Libert.Composition`, repris plus tard par Godot) implémente `ISessionCaptureWriter` de Simulation et transmet les instantanés au store. C'est le premier projet à connaître les deux bibliothèques ; il ne doit pas devenir un emplacement pour les règles métier.

Le projet Persistence ne doit pas devenir un emplacement pour les règles métier.

## 3. Modèle d'instantané

Un `SessionSnapshot` contient au minimum :

| Champ | Règle |
|---|---|
| Id | GUID non vide, identifiant de la sauvegarde |
| SessionId | GUID non vide, identifiant stable de session ; une session a plusieurs sauvegardes |
| Kind | `Manual`, `Automatic` ou `Decisive` |
| FormatVersion | entier strictement positif |
| SimulationInstant | ticks monotones, valeur non négative |
| SavedAtUtc | date de sauvegarde normalisée en UTC |
| PayloadJson | objet JSON, opaque pour la couche de stockage |

Le payload appartient au futur sérialiseur de session. Il ne doit pas contenir de types SQLite ni de références à des objets Godot.

Le format initial vaut 1. Une version inconnue est refusée ; aucune conversion implicite n'est tentée.

Un contenu qui n'est pas un objet JSON valide est refusé à l'écriture et à la lecture. Ce contrôle est fait par le store, en arrière-plan, car il prend plusieurs images pour un gros contenu.

Les types de sauvegarde, définis dans Core parce que la session les choisit, sont :

- `Manual` : demandée par le joueur ;
- `Automatic` : faite par le jeu, y compris avant un arrêt (ARCH-005 §7.2) ;
- `Decisive` : faite avant un événement décisif.

Seules les sauvegardes automatiques sont limitées : le store garde les plus récentes de chaque session (5 par défaut, réglable) et supprime les autres dans la même transaction. Il ne supprime jamais une sauvegarde manuelle ou décisive.

## 4. Schéma SQLite

La base utilise `PRAGMA user_version` comme version de schéma. La version 2 crée :

```sql
CREATE TABLE SessionSnapshots (
    Sequence INTEGER PRIMARY KEY,
    SnapshotId TEXT NOT NULL UNIQUE,
    SessionId TEXT NOT NULL,
    Kind TEXT NOT NULL,
    FormatVersion INTEGER NOT NULL CHECK (FormatVersion > 0),
    SimulationTicks INTEGER NOT NULL CHECK (SimulationTicks >= 0),
    SavedAtUtc TEXT NOT NULL,
    PayloadJson TEXT NOT NULL
);
```

`Sequence` donne l'ordre d'écriture. La dernière sauvegarde est celle qui a la plus grande valeur : l'heure du PC peut reculer, et le temps simulé aussi quand le joueur recharge une ancienne sauvegarde.

La version 1 avait `SessionId` pour clé primaire : une session n'avait qu'une sauvegarde, donc une sauvegarde automatique écrasait une sauvegarde décisive. La migration garde ces sauvegardes, avec leur `SessionId` comme identifiant et le type `Manual`, qui n'est jamais supprimé.

Les GUID sont stockés en texte canonique. Le temps simulé est stocké sous forme d'entier 64 bits. La date UTC utilise le format ISO 8601 round-trip. Le JSON est conservé comme texte UTF-8.

Les migrations sont ordonnées et exécutées dans une transaction, où la version est relue : deux programmes peuvent ouvrir la même base au même moment. Une migration publiée n'est plus modifiée. Une base dont `user_version` est supérieur à la version connue par le binaire est refusée sans être modifiée.

## 5. Contrat opérationnel du premier incrément

`SqliteSessionSnapshotStore` expose :

- `InitializeAsync` : ouvre la base, configure les options nécessaires et applique les migrations.
- `SaveAsync` : valide la version et le contenu du snapshot, puis l'ajoute dans une transaction. Un identifiant déjà utilisé est refusé.
- `LoadAsync` : restitue une sauvegarde par son identifiant, renvoie succès avec valeur nulle si elle est absente et une erreur explicite si le format est inconnu ou le contenu invalide.
- `LoadLatestAsync` : même chose pour la dernière sauvegarde d'une session.
- `ListAsync` : décrit les sauvegardes sans lire leur contenu, de la plus récente à la plus ancienne.
- `DisposeAsync` : attend la fin des opérations déjà demandées ; les suivantes reçoivent `persistence.store_closed`.

Les opérations d'une instance sont exécutées l'une après l'autre dans un thread de fond : SQLite n'a pas d'accès asynchrone, et ses méthodes dites asynchrones bloquent le thread appelant. Chaque opération utilise sa propre connexion SQLite. Les erreurs attendues du fournisseur sont converties en `Result` ; l'annulation reste propagée au demandeur, et rien n'est alors écrit.

## 6. Transactions et intégrité

- Une sauvegarde complète d'un instantané est une seule transaction.
- Les commandes utilisent des paramètres, jamais une concaténation de valeurs utilisateur.
- La base utilise le mode WAL et attend au plus 5 secondes si un autre programme la verrouille.
- Les connexions sont réellement fermées après chaque opération (pas de *pooling*). SQLite vide alors le fichier `-wal` dans la base : entre deux opérations, `session.db` contient toutes les sauvegardes et n'est pas verrouillé.
- Le contrôle d'intégrité SQLite au démarrage et la stratégie de récupération après corruption restent à prototyper.
- Les sauvegardes physiques du fichier SQLite devront utiliser l'API de backup SQLite ou une fermeture/coordination sûre ; copier `session.db` pendant une sauvegarde, ou après un arrêt brutal sans son fichier `-wal`, n'est pas garanti.

## 7. Tests obligatoires

- création et répétition idempotente des migrations ;
- migration d'une base de version 1, échec de migration sans perte et ouvertures simultanées ;
- sauvegarde et relecture exacte ;
- conservation des sauvegardes précédentes, limite des automatiques, refus d'un identifiant déjà utilisé ;
- échec d'écriture sans effet ;
- absence de session ;
- rejet d'une version de base plus récente ;
- rejet d'une version de snapshot inconnue ;
- détection d'un payload JSON corrompu ;
- annulation et accès avant initialisation ;
- sauvegardes simultanées, fermeture pendant des sauvegardes et base verrouillée par un autre programme ;
- test automatique de reprise après un arrêt brutal, à ajouter avant validation finale.

## 8. Limites connues du prototype

Le store actuel persiste un document JSON opaque. Il ne sait pas encore construire ce document à partir des systèmes, entités, personnages, lignées, calendrier d'univers, générateurs aléatoires ou files d'événements. La reprise exacte d'une partie ne sera démontrée qu'après définition et implémentation du sérialiseur de session et de ses composants.

Le format de snapshot versionné ne constitue pas encore une politique de migration des données métier. Les futures migrations devront être explicites, testées sur des fixtures de versions précédentes et ne jamais écraser une sauvegarde source sans stratégie de retour.

Il manque aussi, par rapport à ARCH-001 §12, la version du jeu, le contexte d'univers et d'époque et le statut d'intégrité de chaque sauvegarde. Ces champs seront ajoutés avec le sérialiseur de session, par une nouvelle migration.

## 9. Critères d'acceptation du prototype

1. Le projet Persistence compile sous net10.0 sans dépendance Godot.
2. Les migrations sont transactionnelles et idempotentes.
3. Une sauvegarde est écrite entièrement ou pas du tout, et n'en remplace aucune autre.
4. Les versions inconnues sont refusées explicitement.
5. Les tests unitaires et d'intégration passent sur Windows.
6. La documentation distingue le stockage d'un payload de la sauvegarde complète du monde.
7. Une prochaine étape définit le contrat de sérialisation/restauration de session.
