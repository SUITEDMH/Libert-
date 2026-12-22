# ARCH-004 — Persistance et sauvegardes

**Version :** 0.1  
**Statut :** Brouillon / prototype en cours  
**Dépendances :** ARCH-001, ARCH-002 et ARCH-003  
**Branche de travail :** `feature/engine-foundation`

> Ce document décrit le premier incrément technique de persistance. Il ne prétend pas définir le format final de sauvegarde de tous les domaines du jeu. Les choix seront confirmés par compilation, tests, essais de reprise et validation de l'architecture.

## 1. Objectifs

- Conserver localement l'état sérialisé d'une session.
- Garantir qu'une sauvegarde remplace l'ancienne de manière atomique.
- Identifier explicitement les versions du schéma SQLite et du format de sauvegarde.
- Refuser les versions inconnues plutôt que de les interpréter silencieusement.
- Garder Core et Simulation indépendants de SQLite.
- Permettre des tests sans démarrer Godot.

Hors périmètre du premier incrément : sauvegarde incrémentale, journal d'événements complet, compression, chiffrement, synchronisation cloud, inventaire de plusieurs emplacements, restauration de sauvegardes métier complètes et migration automatique des payloads de contenu.

## 2. Découpage des projets

```text
Libert.Core
    ↑
Libert.Persistence  -> Microsoft.Data.Sqlite
    ↑
Libert.Persistence.Tests
```

- `Libert.Core` ne référence aucune bibliothèque de stockage.
- `Libert.Persistence` référence Core et implémente l'adaptateur SQLite.
- `Libert.Simulation` ne dépend pas de Persistence.
- Le futur point de composition (Godot ou hôte de test) construira le store et lui transmettra les instantanés.

Le projet Persistence ne doit pas devenir un emplacement pour les règles métier.

## 3. Modèle d'instantané

Un `SessionSnapshot` contient au minimum :

| Champ | Règle |
|---|---|
| SessionId | GUID non vide, identifiant stable de session |
| FormatVersion | entier strictement positif |
| SimulationInstant | ticks monotones, valeur non négative |
| SavedAtUtc | date de sauvegarde normalisée en UTC |
| PayloadJson | document JSON opaque pour la couche de stockage |

Le payload appartient au futur sérialiseur de session. Il ne doit pas contenir de types SQLite ni de références à des objets Godot.

Le format initial vaut 1. Une version inconnue est refusée ; aucune conversion implicite n'est tentée.

## 4. Schéma SQLite initial

La base utilise `PRAGMA user_version` comme version de schéma. Le premier schéma crée :

```sql
CREATE TABLE SessionSnapshots (
    SessionId TEXT NOT NULL PRIMARY KEY,
    FormatVersion INTEGER NOT NULL CHECK (FormatVersion > 0),
    SimulationTicks INTEGER NOT NULL CHECK (SimulationTicks >= 0),
    SavedAtUtc TEXT NOT NULL,
    PayloadJson TEXT NOT NULL
);
```

Le GUID est stocké en texte canonique. Le temps simulé est stocké sous forme d'entier 64 bits. La date UTC utilise le format ISO 8601 round-trip. Le JSON est conservé comme texte UTF-8.

Les migrations sont ordonnées et exécutées dans une transaction. Une base dont `user_version` est supérieur à la version connue par le binaire est refusée sans tentative de rétrogradation.

## 5. Contrat opérationnel du premier incrément

`SqliteSessionSnapshotStore` expose :

- `InitializeAsync` : ouvre la base, configure les options nécessaires et applique les migrations.
- `SaveAsync` : valide la version du snapshot puis effectue un insert ou remplacement atomique par SessionId dans une transaction.
- `LoadAsync` : restitue le snapshot, renvoie succès avec valeur nulle si absent et une erreur explicite si le format est inconnu ou le payload invalide.

Les opérations d'une instance sont sérialisées. Chaque opération utilise sa propre connexion SQLite. Les erreurs attendues du fournisseur sont converties en `Result`; l'annulation reste propagée au demandeur.

## 6. Transactions et intégrité

- Une sauvegarde complète d'un instantané est une seule transaction.
- Le remplacement d'une session ne doit jamais laisser une ligne partiellement mise à jour.
- Les commandes utilisent des paramètres, jamais une concaténation de valeurs utilisateur.
- La base utilise le mode WAL et une attente bornée en cas de verrouillage.
- Le contrôle d'intégrité SQLite au démarrage et la stratégie de récupération après corruption restent à prototyper.
- Les sauvegardes physiques du fichier SQLite devront utiliser l'API de backup SQLite ou une fermeture/coordination sûre ; copier simplement un fichier en mode WAL n'est pas garanti.

## 7. Tests obligatoires

- création et répétition idempotente des migrations ;
- sauvegarde et relecture exacte ;
- remplacement atomique d'un instantané existant ;
- absence de session ;
- rejet d'une version de base plus récente ;
- rejet d'une version de snapshot inconnue ;
- détection d'un payload JSON corrompu ;
- annulation et accès avant initialisation ;
- tests de concurrence et de reprise après interruption à ajouter avant validation finale.

## 8. Limites connues du prototype

Le store actuel persiste un document JSON opaque. Il ne sait pas encore construire ce document à partir des systèmes, entités, personnages, lignées, calendrier d'univers, générateurs aléatoires ou files d'événements. La reprise exacte d'une partie ne sera démontrée qu'après définition et implémentation du sérialiseur de session et de ses composants.

Le format de snapshot versionné ne constitue pas encore une politique de migration des données métier. Les futures migrations devront être explicites, testées sur des fixtures de versions précédentes et ne jamais écraser une sauvegarde source sans stratégie de retour.

## 9. Critères d'acceptation du prototype

1. Le projet Persistence compile sous net10.0 sans dépendance Godot.
2. Les migrations sont transactionnelles et idempotentes.
3. Les sauvegardes sont remplacées atomiquement.
4. Les versions inconnues sont refusées explicitement.
5. Les tests unitaires et d'intégration passent sur Windows.
6. La documentation distingue le stockage d'un payload de la sauvegarde complète du monde.
7. Une prochaine étape définit le contrat de sérialisation/restauration de session.
