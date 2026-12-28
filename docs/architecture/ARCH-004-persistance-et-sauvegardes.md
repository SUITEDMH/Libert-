# ARCH-004 — Persistance et sauvegardes

**Version :** 1.3
**Statut :** Proposé
**Dépendances :** ARCH-001, ARCH-002, ARCH-003, ARCH-005, ARCH-006
**Document parent :** ARCH-001 — Architecture générale
**Décisions techniques applicables :** ADR-0019 (versionnement des contenus différé), ADR-0007 (mesure de performance hors tests)

> Document porté à v1.0 le 2026-12-23 : le stockage SQLite, la chaîne de sauvegarde de session et la restauration par systèmes sont écrits, testés et fusionnés (SES-009, SES-012, SES-018). Ce qui reste ouvert est indiqué comme tel ; le format final de tous les domaines du jeu n'est pas prétendu ici.
> Document porté à v1.3 le 2026-12-23 : les champs de métadonnées d'ARCH-001 §12 (version du jeu, contexte d'univers, statut d'intégrité) sont écrits, lus, migrés (schéma v3) et testés ; la capture hors lock de session est sortie (SES-022, §8.3).

## 1. Objectifs

- Conserver localement l'état sérialisé d'une session.
- Garantir qu'une sauvegarde est écrite entièrement ou pas du tout, et qu'elle n'en remplace jamais une autre (ARCH-001 §12).
- Ne jamais bloquer le jeu plus longtemps que nécessaire pendant une sauvegarde, et toujours rendre l'erreur visible si elle échoue.
- Identifier explicitement les versions du schéma SQLite et du format de sauvegarde ; refuser les versions inconnues plutôt que de les interpréter silencieusement.
- Garder Core et Simulation indépendants de SQLite ; permettre tous les tests sans démarrer Godot.

Hors périmètre : sauvegarde incrémentale, journal d'événements complet, compression, chiffrement, synchronisation cloud, emplacements nommés par le joueur, migration automatique des payloads de contenu (ADR-0019).

## 2. Découpage des projets

```text
Libert.Core
    ↑
Libert.Persistence  -> Microsoft.Data.Sqlite
    ↑
Libert.Simulation   (codecs de capture, sans dépendance SQLite)
    ↑
Libert.Composition -> Simulation, Persistence, AI, Characters, World, Economy
    ↑
Libert.Composition.Tests
```

- `Libert.Core` ne référence aucune bibliothèque de stockage.
- `Libert.Persistence` référence Core et implémenté l'adaptateur SQLite ; aucune règle métier n'y vit.
- `Libert.Simulation` ne dépend pas de Persistence.
- Le point de composition (`Libert.Composition`, repris plus tard par Godot) implémente `ISessionCaptureWriter` de Simulation et transmet les instantanés au store. C'est le premier projet à connaître les deux bibliothèques ; il ne doit pas devenir un emplacement pour les règles métier.
- `Libert.Composition` référence aussi les modules de contenu, et seulement pour `SessionCodecs` : le registre de codecs est la clôture du format de sauvegarde, il doit nommer tous les composants que les modules savent écrire. Aucune règle de jeu ne remonte par ces références ; un module qui ajoute un composant ajoute son codec dans `SessionCodecs`, et le test de couverture échoue tant que ce n'est pas fait.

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
| GameVersion | texte non vide (refus vide : `persistence.invalid_game_version`) ; version du jeu qui a écrit la sauvegarde ; valeur par défaut documentée `unknown` pour les prototypes |
| UniverseContext | texte ou null ; contexte d'univers et d'époque, null tant qu'il n'est pas défini (Phase 4) |
| IntegrityStatus | `complete` (écriture), `legacy` (lignes migrées par les schémas 1 → 3 et 2 → 3) ou `unknown` ; une valeur inconnue est refusée à la lecture (`persistence.unknown_integrity_status`) |

Le payload porte aussi, pour chaque système capturé, son cycle de vie (`active`, `disabled` ou `faulted`) : une session sauvegardée pendant qu'un module était en panne se restaure avec ce module hors service, au lieu de le faire revivre sans que le joueur l'ait demandé. Le champ est optionnel en lecture, donc une sauvegarde écrite avant lui reste lisible et vaut « rien à dire sur le cycle de vie ». Un cycle de vie qu'une session en cours ne peut pas avoir entre deux ticks (`stopped`, `initializing`, etc.) est refusé (`composition.invalid_capture_payload`).

Le payload est produit par la chaîne de capture (§5) ; il ne contient ni type SQLite ni référence Godot. Le format initial vaut 1 ; une version inconnue est refusée, aucune conversion implicite. Un contenu qui n'est pas un objet JSON valide est refusé à l'écriture et à la lecture.

Les métadonnées sont arrêtées à l'écriture par le writer de capture (§5) : `GameVersion` provient de sa configuration, `IntegrityStatus` vaut `complete` pour toute écriture neuve, `UniverseContext` est transmis tel quel. Une ligne créée par une migration porte `legacy` : son payload est intact mais ses colonnes de métadonnées sont nées après coup, et le lecteur le dit explicitement.

Types de sauvegarde (choisis par la session, définis dans Core) :

- `Manual` : demandée par le joueur ;
- `Automatic` : faite par le jeu, y compris avant un arrêt (ARCH-005 §7.2) ;
- `Decisive` : faite avant un événement décisif.

Seules les sauvegardes automatiques sont limitées : le store garde les plus récentes de chaque session (`RetentionCount`, 5 par défaut) et supprime les autres dans la même transaction. Une sauvegarde manuelle ou décisive n'est jamais supprimée par la rétention.

## 4. Schéma SQLite

La base utilise `PRAGMA user_version` comme version de schéma. La version courante (3) a pour origine le schéma de la version 2, auquel la version 3 ajoute les colonnes de métadonnées (§3) :

```sql
CREATE TABLE SessionSnapshots (
    Sequence INTEGER PRIMARY KEY,
    SnapshotId TEXT NOT NULL UNIQUE,
    SessionId TEXT NOT NULL,
    Kind TEXT NOT NULL,
    FormatVersion INTEGER NOT NULL CHECK (FormatVersion > 0),
    SimulationTicks INTEGER NOT NULL CHECK (SimulationTicks >= 0),
    SavedAtUtc TEXT NOT NULL,
    PayloadJson TEXT NOT NULL,
    GameVersion TEXT NOT NULL DEFAULT 'unknown',
    UniverseContext TEXT,
    IntegrityStatus TEXT NOT NULL DEFAULT 'legacy'
);
```

`Sequence` donne l'ordre d'écriture : la dernière sauvegarde est celle de plus grande valeur, car l'heure du PC peut reculer et le temps simulé recouvre quand le joueur recharge une ancienne sauvegarde.

La version 1 avait `SessionId` pour clé primaire : une session n'avait qu'une sauvegarde, donc une sauvegarde automatique écrasait une sauvegarde décisive. La migration version 1 → 2 préserve les sauvegardes existantes (type `Manual`, jamais supprimé). La migration version 2 → 3 (et 1 → 3, qui l'inclut) ajoute les colonnes de métadonnées avec leurs valeurs par défaut : les lignes d'avant l'ajout deviennent `legacy` avec `GameVersion = 'unknown'`, sans réécriture de payload.

Conventions : GUID en texte canonique ; temps simulé en entier 64 bits ; dates UTC en ISO 8601 round-trip ; JSON en texte UTF-8 ; clés étrangères activées.

Les migrations sont ordonnées, transactionnelles, et relisent la version dans la transaction (ouvertures simultanées). Une migration publiée n'est plus modifiée. Une base dont `user_version` est supérieur à la version connue du binaire est refusée sans être modifiée.

## 5. Chaîne de sauvegarde et de restauration (SES-006/010/012/018)

### 5.1 Capture (avant écriture)

1. Capture en deux temps (SES-022) : sous le lock de session, `EntityStoreSystem.CaptureRawState` copie ids, définitions et valeurs de composants (copie rapide de valeurs immutables, sans codec ni JSON) ; hors du lock, dans la chaîne de fond de `SessionSaveQueue`, `EncodeState` sérialise cette copie en JSON par les `EntityStoreCodec` enregistrés par module. Un état par système, dans l'ordre d'enregistrement (ordre stable) ; les systèmes dont l'encodage est peu coûteux encodent directement sous le lock.
2. `SessionCoordinator` capture **tous** les systèmes enregistrés (registre obligatoire : un système non référencé ou un état manquant est un refus) et construit le payload JSON.
3. La session demande l'écriture au writer (`ISessionCaptureWriter`), qui transmet le snapshot au store.

### 5.2 Cycle de vie de la demande de sauvegarde

- `SessionCoordinatorRequest.Save` est mis **en file** ; l'état passe `SaveQueued` → `SaveRunning` (écriture en cours, la session continue de tourner) → retour à l'état précédent si succès.
- **Échec** : l'état passe `SaveFailed` et **y reste** — le jeu ne croit pas que la sauvegarde est faite. La première erreur est conservée (`SaveResult.Error` / `SaveResult.UnknownError`) et **rendue à l'appelant** (le file d'attente est consommé jusqu'au bout avec `CancellationToken.None` ; rien n'est abandonné à mi-chemin).
- Le résultat est attendu **jusqu'à la fin de l'écriture** par le demandeur : la session ne reprend pas sur une sauvegarde qu'elle croit écrite.
- Garde anti-réentrance (`StartSaveUnsafe` / `InitializeRestored`, SES-017) : l'initialisation d'une session restaurée ne peut pas démarrer une sauvegarde concurrente de sa propre restauration.

### 5.3 Restauration

1. Le payload est **parsé intégralement avant toute mutation** (un payload corrompu ne modifie rien).
2. Chaque système reçoit son état par `RestoreState` ; un parseur lit **en lecture seule** — lire l'état du monde hors restauration, ou écrire un état que l'on ne possède pas, est un refus (SES-010).
3. Un état inconnu, un système absent du registre, une référence nulle ou en échec : refus, pas de valeur par défaut silencieuse.

Pour une capture legacy sans `contentVersions`, il existe une exception explicitement
limitée : un système stateless portant `AllowMissingFromLegacyCapture` peut être absent.
Actuellement seul `ai.health` porte ce marqueur ; il reprend depuis les composants du
store restauré et une planification neuve. Les systèmes avec état propre, les captures
modernes et toute autre absence restent refusés (`scheduler.restore_missing_system`).
La prochaine sauvegarde réintroduit le système capturé. Cette exception ne rend pas
automatiquement lisible une capture corrompue ou incomplète au sens moderne.

Un chemin distinct, décrit dans ARCH-009, restaure une `WorldRegion` dans un store déjà
peuplé : il sélectionne la fermeture des dépendances de la région, réutilise les entités
identiques et refuse tout conflit sans modifier le store. Il ne change ni le payload
SQLite ni l’exigence de store vide de la restauration complète `RestoreState`.

### 5.4 Contrat du store (`SqliteSessionSnapshotStore`)

- `InitializeAsync` : ouvre la base, applique les migrations.
- `SaveAsync` : valide version et contenu (objet JSON), insère dans une transaction ; identifiant déjà utilisé → refus.
- `LoadAsync` / `LoadLatestAsync` : succès avec valeur nulle si absent ; erreur explicite si format inconnu ou contenu invalide.
- `ListAsync` : décrit sans lire les payloads, du plus récent au plus ancien.
- `DisposeAsync` : attend les opérations en cours ; les suivantes reçoivent `persistence.store_closed`.
- Opérations sérialisées sur un thread de fond, une connexion SQLite par opération (pas de pooling : entre deux opérations, `session.db` + `-wal` sont complets et non verrouillés), erreurs du fournisseur converties en `Result`, annulation propagée sans rien écrire.

## 6. Transactions et intégrité

- Une sauvegarde = une seule transaction ; paramètres toujours liés, jamais de concaténation.
- Mode WAL, attente maximale de 5 secondes si un autre programme verrouille.
- Échec d'un writer testé : la transaction existante est **préservée** (le témoin écrit avant échec survit, celui d'après est annulé).
- Le contrôle d'intégrité SQLite au démarrage et la récupération après corruption restent à prototyper.
- Les sauvegardes physiques du fichier devront utiliser l'API backup SQLite ou une fermeture sûre ; copier `session.db` pendant une écriture, ou après un arrêt brutal sans `-wal`, n'est pas garanti.

## 7. Tests (exigés, existants)

Couverts aujourd'hui (503 tests Release + Debug, gate quotidienne) :

- migrations idempotentes, répétées, migration de la base version 1, migration échouée sans perte, ouverture refusée d'une base plus récente ;
- métadonnées d'ARCH-001 §12 (SES-023) : migration 2 → 3 avec les valeurs par défaut (`unknown`, `legacy`, contexte nul), round-trip des trois champs, version de jeu vide refusée à la construction, statut d'intégrité inconnu refusé à la lecture (`persistence.unknown_integrity_status`), writer qui porte la version de jeu configurée ;
- sauvegarde puis relecture exacte ; identifiant déjà utilisé refusé ; payload non objet JSON refusé (écriture) ; payload corrompu détecté (lecture) ; version de snapshot inconnue refusée ;
- rétention : limite des automatiques, manuelles/décisives jamais supprimées, remplacement des plus anciennes ;
- accès avant initialisation ; opération après fermeture (`persistence.store_closed`) ; annulation sans écriture ;
- sauvegardes simultanées ; fermeture pendant des sauvegardes ; base verrouillée par un autre programme ;
- fixtures WAL + clés étrangères ; écriture qui échoue sans corrompre l'existant ;
- chaîne de session : capture → écriture → restauration → reprise (suites `SessionNeedsTests`, `FamilyRestoreTests`, `PersonalityHistoryRestoreTests`, `SessionCoordinatorTests`, …) ; premiers refus du parseur ; attente du résultat d'écriture ; première erreur conservée ; états `SaveFailed` et file vidée jusqu'à l'arrêt ;
- reprise après **arrêt brutal** : un store jamais fermé ne retient aucune connexion (chaque opération ferme la sienne) — une réouverture fraîche relit la sauvegarde (`ReopenWithoutDisposing_StillLoadsTheSavedSnapshot`, v1.1) ;
- capture en deux temps (SES-022) : l'encodage bloque en tâche de fond pendant que la simulation continue de tourner, deux sauvegardes s'écrivent dans leur ordre, un composant sans codec est refusé avec le même code `scheduler.capture_state_failed`, et le raw copy reste fidèle à l'état du moment même si le store bouge après (`RawCapture_KeepsTheStateAtCaptureTimeWhenTheStoreMovesOn`, `DeferredEncode_RunsOffTheLockWhileTheGameKeepsPlaying`, `SaveWithAComponentThatHasNoCodec_IsRefusedAndChangesNothing`).

Aucun test de la liste n'est plus en attente.

## 8. Limites connues et chantiers ouverts

1. **Champs d'ARCH-001 §12 (fermé en SES-023)** : version du jeu, contexte d'univers et d'époque, statut d'intégrité sont écrits, lus et migrés (schéma v3, §3-§4). Ce qui reste ouvert : le contexte d'univers vaut null tant que la Phase 4 ne définit pas le monde, et la version de jeu vaut `unknown` tant qu'aucune configuration de jeu ne la fournit.
2. **Versions de contenus** : non implémentées, décision ADR-0019 de les établir dès l'entrée des contenus en production — la convention de référence est dans `docs/README.md` (§ Versionnement documentaire).
3. **Capture synchrone sous le lock (fermé en SES-022)** : la copie brute sous lock mesure 10,8 ms à 10 000 entités (0,05 ms à 100), l'encodage se fait hors lock dans la chaîne d'écriture (ARCH-007 §3.3 et §5) ; le budget de tick reste 4 ms.
4. **Identifiants de contenu et version de capture** : différés avec les versions de contenus (2).
5. **Sauvegarde « incrémente-free » et emplacements joueurs** : hors périmètre (§1), à définir avec l'UI Godot.

## 8 bis. Câblage de l'hôte (sauvegardes à cadence et à la fermeture)

Analyse d'impact avant le code, parce que ce qui touche au démarrage touche à tout.

**Ce que l'hôte fait maintenant** (`godot/Main.Saves.cs`, appelé depuis
`InitializeAsync`) :

1. au démarrage, ouvre `user://saves/session.db` (`SqliteSessionSnapshotStore`,
   cinq sauvegardes automatiques gardées) et en construit l'écrivain
   (`SqliteSessionCaptureWriter`, version de jeu `0.1.0-prototype`) ;
2. passe à la session des `SessionSaveOptions` avec une cadence de vingt secondes
   de temps de jeu ;
3. à la demande de fermeture de la fenêtre, appelle `SaveAndStopAsync`, journalise
   le résultat, ferme la base, puis quitte.

**Ce qui n'est pas modifié dans les contrats partagés** : aucun. `SessionSaveOptions`,
`ISessionCaptureWriter`, `SessionCoordinator.SaveAsync` / `SaveAndStopAsync`,
`SqliteSessionSnapshotStore` et `SqliteSessionCaptureWriter` existaient déjà et sont
utilisés tels quels. Le seul code neuf est côté hôte, plus l'argument `--no-saves`
pour que les hooks sans fenêtre n'écrivent rien.

**Décisions prises à ce niveau, et pourquoi** :

| Décision | Raison |
|---|---|
| Une base qui ne s'ouvre pas n'empêche pas de jouer | Un jeu qui ne peut pas sauvegarder reste un jeu ; il le dit une fois et continue. La session est alors créée sans options de sauvegarde, et un `SaveAsync` refuse par `session.saves_not_configured`. |
| La fermeture sauvegarde puis quitte, même si la sauvegarde est refusée | Un joueur qui demande à quitter ne doit pas être piégé par un disque plein. Le refus est écrit dans le journal avec son code et son message, et la partie n'est pas enregistrée : c'est dit, pas caché. |
| La cadence est de vingt secondes de temps de jeu | Assez court pour qu'une reprise perde peu, assez long pour ne pas écrire en boucle ; la rétention en garde cinq, donc environ cent secondes d'historique. |
| La capture d'une fermeture dit `Paused` | La sauvegarde précède l'arrêt, par construction : la reprise part donc d'une session en pause, pas d'une session arrêtée. |

**La reprise, telle qu'elle est branchée** : au démarrage, `SessionResume.DecideAsync`
lit la plus récente sauvegarde et rend `Fresh`, `Resumable` ou `Refused`. Une sauvegarde
inutilisable ne fait jamais retomber sur une plus ancienne. Quand la décision est
`Resumable` et que `--new-game` n'est pas passé, la session est créée avec
l'identifiant de la capture et ouverte par `InitializeRestoredAsync` ; les étapes de
création du monde sont sautées, et la vue est reconstruite à partir du store restauré
(`AdoptRestoredWorld`), sans créer une seule entité.

| Décision de reprise | Raison |
|---|---|
| Le climat n'est créé que pour une partie neuve | La restauration exige un store vide. La reprise retrouve l'unique climat de la capture au lieu d'en créer un avant le chargement. |
| L'apparence par défaut n'est pas réappliquée à un personnage restauré | L'avatar est construit depuis les caractéristiques restaurées, pour conserver la tenue et les couleurs de la sauvegarde. |
| Le joueur est retrouvé par son nom (`CharacterLookup.Named`) | Le format de sauvegarde ne dit pas quelle entité est le joueur, et le changer pour le dire toucherait au payload. Un nom porté par deux personnages est un refus (`character.name_ambiguous`), jamais un choix. Limite connue, écrite ici : la reprise refuse donc ce cas plutôt que de deviner. |
| Le camp est retrouvé par son nom (`Zones.Named`) | Même règle pour les zones, pour la même raison. |
| Une reprise qui ne trouve pas le joueur ou le camp arrête le démarrage avec un message qui dit de relancer avec `--new-game` | Reconstruire une partie neuve après une restauration à moitié adoptée demanderait de remplacer le store et les systèmes en cours de démarrage : trop de chemins pour un cas qui suppose une sauvegarde complète mais sans joueur. Refuser nettement vaut mieux que deviner. |
| L'avis « Partie reprise, sauvegarde du ... » s'efface, le statut garde `Origine : partie reprise` | Le joueur voit d'où il repart sans qu'on lui prenne l'écran. |

## 9. Critères d'acceptation

1. ✅ Persistence compile sous net10.0 sans dépendance Godot ; Simulation ne référence pas Persistence.
2. ✅ Migrations transactionnelles et idempotentes ; base plus récente refusée.
3. ✅ Une sauvegarde est écrite entièrement ou pas du tout, et n'en remplace aucune autre.
4. ✅ Versions inconnues refusées explicitement, payload illisible refusé des deux côtés.
5. ✅ Gate Release + Debug verte (494 tests) — à relancer sur Windows au moment de la validation.
6. ✅ Documentation : ce document distingue le stockage d'un payload de la sauvegarde complète du monde.
7. ✅ Reprise après arrêt brutal testée automatiquement (§7).
8. ⬜ Validation du porteur du projet sur ce document (Statut `Proposé` → `Validé`).
