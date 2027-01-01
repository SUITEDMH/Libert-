# ARCH-004 — Persistance et sauvegardes

**Version :** 1.6
**Statut :** Proposé
**Dépendances :** ARCH-001, ARCH-002, ARCH-003, ARCH-005, ARCH-006
**Document parent :** ARCH-001 — Architecture générale
**Décisions techniques applicables :** ADR-0007 (mesure de performance hors tests) ; ADR distinct à créer pour le versionnement des contenus différé

> Document porté à v1.0 le 2026-12-23 : le stockage SQLite, la chaîne de sauvegarde de session et la restauration par systèmes sont écrits, testés et fusionnés (SES-009, SES-012, SES-018). Ce qui reste ouvert est indiqué comme tel ; le format final de tous les domaines du jeu n'est pas prétendu ici.
> Document porté à v1.3 le 2026-12-23 : les champs de métadonnées d'ARCH-001 §12 (version du jeu, contexte d'univers, statut d'intégrité) sont écrits, lus, migrés (schéma v3) et testés ; la capture hors lock de session est sortie (SES-022, §8.3).
> Revue d'implémentation le 2026-12-30 : l'identité du joueur est persistée par le composant `character.player`, avec fallback legacy strict. Le socle des slots, du checkpoint et des sauvegardes nommées est implémenté avec le schéma SQLite v5, ainsi que les workflows Godot F5/F6/F7 et de sélection de reprise par slot, testés headless. Le statut du document reste **Proposé** ; la validation humaine Windows du parcours joueur reste ouverte.
> Revue v1.5 le 2026-12-30 : les colonnes requises du schéma sont validées à l'initialisation avant migration/WAL et après migration, avec la même règle dans `RecoverAsync`. Une base version courante incomplète est refusée sans modification.
> Revue v1.6 le 2026-12-30 : la récupération automatique SQLite est livrée en opt-in avec un chemin de backup explicite. Une copie SQLite cohérente et validée est rafraîchie après chaque sauvegarde ou renommage ; un échec secondaire reste visible sans annuler la sauvegarde principale commitée. Sans backup valide, l'hôte continue sans sauvegarde avec avertissement et ne supprime pas la base corrompue.

## 1. Objectifs

- Conserver localement l'état sérialisé d'une session.
- Garantir qu'une sauvegarde est écrite entièrement ou pas du tout, et qu'elle n'en remplace jamais une autre (ARCH-001 §12).
- Ne jamais bloquer le jeu plus longtemps que nécessaire pendant une sauvegarde, et toujours rendre l'erreur visible si elle échoue.
- Identifier explicitement les versions du schéma SQLite et du format de sauvegarde ; refuser les versions inconnues plutôt que de les interpréter silencieusement.
- Garder Core et Simulation indépendants de SQLite ; permettre tous les tests sans démarrer Godot.

Hors périmètre de ce socle : sauvegarde incrémentale, journal d'événements complet, compression, chiffrement, synchronisation cloud et migration automatique des payloads de contenu (ADR distinct à créer). Les slots sont une métadonnée SQLite versionnée, le checkpoint est un type de snapshot distinct et le nom est une métadonnée facultative hors payload. Les workflows Godot F5/F6/F7 et de slots sont implémentés et testés headless, mais le présent document `Proposé` ne vaut pas validation humaine de ces workflows par le porteur.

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
| Kind | `Manual`, `Automatic`, `Decisive` ou `Checkpoint` |
| FormatVersion | entier strictement positif |
| SlotId | identifiant de slot non vide ; `default` pour les lignes legacy migrées en v4 |
| Name | `SaveName` facultatif, non vide si présent, 64 caractères maximum, sans caractère de contrôle ; libellé hors payload et non identité unique |
| SimulationInstant | ticks monotones, valeur non négative |
| SavedAtUtc | date de sauvegarde normalisée en UTC |
| PayloadJson | objet JSON, opaque pour la couche de stockage |
| GameVersion | texte non vide (refus vide : `persistence.invalid_game_version`) ; version du jeu qui a écrit la sauvegarde ; valeur par défaut documentée `unknown` pour les prototypes |
| UniverseContext | texte ou null ; contexte d'univers et d'époque, null tant qu'il n'est pas défini (Phase 4) |
| IntegrityStatus | `complete` (écriture) ou `legacy` (lignes migrées par les schémas 1 → 3 et 2 → 3) ; toute autre valeur, y compris `unknown`, est refusée à la lecture (`persistence.unknown_integrity_status`) |

Le payload porte aussi, pour chaque système capturé, son cycle de vie (`active`, `disabled` ou `faulted`) : une session sauvegardée pendant qu'un module était en panne se restaure avec ce module hors service, au lieu de le faire revivre sans que le joueur l'ait demandé. Le champ est optionnel en lecture, donc une sauvegarde écrite avant lui reste lisible et vaut « rien à dire sur le cycle de vie ». Un cycle de vie qu'une session en cours ne peut pas avoir entre deux ticks (`stopped`, `initializing`, etc.) est refusé (`composition.invalid_capture_payload`).

Le payload est produit par la chaîne de capture (§5) ; il ne contient ni type SQLite ni référence Godot. Le format initial vaut 1 ; une version inconnue est refusée, aucune conversion implicite. Un contenu qui n'est pas un objet JSON valide est refusé à l'écriture et à la lecture.

Les métadonnées sont arrêtées à l'écriture par le writer de capture (§5) : `GameVersion` provient de sa configuration, `IntegrityStatus` vaut `complete` pour toute écriture neuve, `UniverseContext` est transmis tel quel, `SlotId` provient du writer ou vaut `default` pour les appels legacy et `Name` est transmis uniquement par un appel nommé explicite. Une ligne créée par une migration porte `legacy` lorsque ses colonnes de métadonnées d'intégrité sont nées après coup ; les migrations des slots v4 et des noms v5 ne changent ni le payload ni le statut d'intégrité. `RenameAsync` modifie uniquement `SaveName` pour le couple exact `(SnapshotId, SlotId)`.

Types de sauvegarde (choisis par la session, définis dans Core) :

- `Manual` : demandée par le joueur ;
- `Automatic` : faite par le jeu, y compris avant un arrêt (ARCH-005 §7.2) ;
- `Decisive` : faite avant un événement décisif ;
- `Checkpoint` : point de reprise distinct, demandé sans remplacer une sauvegarde existante.

Seules les sauvegardes automatiques sont limitées : le store garde les plus récentes de chaque couple `(SessionId, SlotId)` (`RetentionCount`, 5 par défaut) et supprime les autres dans la même transaction. Une sauvegarde manuelle, décisive ou checkpoint n'est jamais supprimée par la rétention. La rétention d'un slot ne peut donc pas effacer les sauvegardes automatiques d'un autre slot.

## 4. Schéma SQLite

La base utilise `PRAGMA user_version` comme version de schéma. La version courante (5) ajoute `SaveName` à la version 4, qui avait elle-même ajouté `SlotId` à la version 3 et les colonnes de métadonnées (§3) :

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
    IntegrityStatus TEXT NOT NULL DEFAULT 'legacy',
    SlotId TEXT NOT NULL DEFAULT 'default',
    SaveName TEXT
);
```

`Sequence` donne l'ordre d'écriture : la dernière sauvegarde est celle de plus grande valeur, car l'heure du PC peut reculer et le temps simulé recouvre quand le joueur recharge une ancienne sauvegarde.

La version 1 avait `SessionId` pour clé primaire : une session n'avait qu'une sauvegarde, donc une sauvegarde automatique écrasait une sauvegarde décisive. La migration version 1 → 2 préserve les sauvegardes existantes (type `Manual`, jamais supprimé). La migration version 2 → 3 (et 1 → 3, qui l'inclut) ajoute les colonnes de métadonnées avec leurs valeurs par défaut : les lignes d'avant l'ajout deviennent `legacy` avec `GameVersion = 'unknown'`, sans réécriture de payload.

La migration version 3 → 4 exécute `ALTER TABLE SessionSnapshots ADD COLUMN SlotId TEXT NOT NULL DEFAULT 'default'`. Toutes les lignes existantes sont donc rattachées explicitement au slot `default`, sans réécriture de payload, de session, de type ou de métadonnées d'intégrité. La migration version 4 → 5 exécute `ALTER TABLE SessionSnapshots ADD COLUMN SaveName TEXT` : les lignes existantes restent sans nom, sans changement de slot, de payload ou d'identité de reprise. Une base dont la version est supérieure à celle connue du binaire reste refusée sans modification.

Conventions : GUID en texte canonique ; temps simulé en entier 64 bits ; dates UTC en ISO 8601 round-trip ; JSON en texte UTF-8 ; clés étrangères activées.

Les migrations sont ordonnées, transactionnelles, et relisent la version dans la transaction (ouvertures simultanées). Une migration publiée n'est plus modifiée. Une base dont `user_version` est supérieur à la version connue du binaire est refusée sans être modifiée.

## 5. Chaîne de sauvegarde et de restauration (SES-006/010/012/018)

### 5.1 Capture (avant écriture)

1. Capture en deux temps (SES-022) : sous le lock de session, `EntityStoreSystem.CaptureRawState` copie ids, définitions et valeurs de composants (copie rapide de valeurs immutables, sans codec ni JSON) ; hors du lock, dans la chaîne de fond de `SessionSaveQueue`, `EncodeState` sérialise cette copie en JSON par les `EntityStoreCodec` enregistrés par module. Un état par système, dans l'ordre d'enregistrement (ordre stable) ; les systèmes dont l'encodage est peu coûteux encodent directement sous le lock.
2. `SessionCoordinator` capture **tous** les systèmes enregistrés (registre obligatoire : un système non référencé ou un état manquant est un refus) et construit le payload JSON.
3. La session demande l'écriture au writer (`ISessionCaptureWriter`), qui transmet le snapshot au store. Le writer porte le `SaveSlotId` ; le coordinateur n'a pas besoin de connaître SQLite ou le slot, ce qui garde Simulation indépendant de Persistence. Un writer `INamedSessionCaptureWriter` peut aussi recevoir `SaveNamedAsync` et le `SaveName` ; sans cette interface, l'écriture nommée est refusée au lieu de perdre silencieusement le nom.

### 5.2 Cycle de vie de la demande de sauvegarde

- `SessionCoordinatorRequest.Save` est mis **en file** ; l'état passe `SaveQueued` → `SaveRunning` (écriture en cours, la session continue de tourner) → retour à l'état précédent si succès.
- **Échec** : l'état passe `SaveFailed` et **y reste** — le jeu ne croit pas que la sauvegarde est faite. La première erreur est conservée (`SaveResult.Error` / `SaveResult.UnknownError`) et **rendue à l'appelant** (le file d'attente est consommé jusqu'au bout avec `CancellationToken.None` ; rien n'est abandonné à mi-chemin).
- Le résultat est attendu **jusqu'à la fin de l'écriture** par le demandeur : la session ne reprend pas sur une sauvegarde qu'elle croit écrite.
- Garde anti-réentrance (`StartSaveUnsafe` / `InitializeRestored`, SES-017) : l'initialisation d'une session restaurée ne peut pas démarrer une sauvegarde concurrente de sa propre restauration.

### 5.3 Restauration

1. Le payload est **parsé intégralement avant toute mutation** (un payload corrompu ne modifie rien).
2. Chaque système reçoit son état par `RestoreState` ; un parseur lit **en lecture seule** — lire l'état du monde hors restauration, ou écrire un état que l'on ne possède pas, est un refus (SES-010).
3. Un état inconnu, un système absent du registre, une référence nulle ou en échec : refus, pas de valeur par défaut silencieuse.

Les codecs de composants utilisent `ComponentCodecJson` pour une lecture stricte : entrée absente ou malformée retournée en échec, propriétés dupliquées et champs inconnus refusés, profondeur JSON bornée. `HasClosedProperties` valide les objets fermés et `HasOnlyProperties` conserve les champs facultatifs avec détection des doublons ; les validateurs utilisent un masque de propriétés borné. Les codecs autonomes d’objectif et les états imbriqués appliquent les mêmes règles sans reparsing inutile. Les clés et les formes JSON valides existantes ne changent pas ; un tableau immuable non initialisé est refusé à l’écriture plutôt que converti en état vide. Lors de `RestoreSelected`, deux JSON canoniques identiques sont comparés par chaîne avant tout parsing ; une différence de formatage conserve le repli `JsonNode.DeepEquals`, et une divergence réelle refuse la réconciliation sans mutation.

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

- `InitializeAsync` : ouvre la base, vérifie son intégrité SQLite et les colonnes requises du schéma avant migration/WAL, puis valide le schéma après migration. Sans `recoveryBackupPath`, une base corrompue ou incomplète est refusée avec `persistence.database_initialize_failed`. Avec ce chemin explicite, une corruption reconnue (image SQLite malformée, échec d’intégrité ou schéma invalide) tente une restauration depuis une copie validée du backup ; une base absente avec un backup existant est restaurée plutôt que traitée comme une partie neuve. Une base plus récente, verrouillée ou en permission refusée n’est jamais remplacée, y compris par `RecoverAsync` manuel. Si aucun backup valide n’est disponible, l’initialisation échoue sans effacer la base et l’hôte Godot continue sans sauvegarde avec avertissement.
- `SaveAsync` : valide version et contenu (objet JSON), insère dans une transaction ; identifiant déjà utilisé → refus. Le nom facultatif est écrit dans `SaveName` sans modifier le payload. Quand `recoveryBackupPath` est configuré, une copie SQLite cohérente est reconstruite et validée après chaque sauvegarde commitée. Un échec de cette copie secondaire est exposé par `LastRecoveryBackupError` sans changer le résultat de la sauvegarde principale.
- `RenameAsync(snapshotId, slotId, name)` : valide le nom et modifie uniquement la ligne exacte `(SnapshotId, SlotId)` ; une ligne absente ou un autre slot est refusé sans fallback, et les doublons de noms sont autorisés. Le backup de récupération configuré est également rafraîchi après un renommage commité.
- `BackupAsync(destinationPath)` : copie en ligne SQLite vers un nouveau fichier, sans écraser une destination existante. Le fichier temporaire est écrit dans le dossier de destination puis déplacé atomique ; un échec ou une annulation ne laisse pas de destination partielle. Le rafraîchissement interne du backup de récupération utilise des fichiers temporaires et un remplacement atomique : il ne passe pas par `BackupAsync` sur une destination existante et conserve l’ancienne copie si la validation ou le remplacement échoue.
- `RecoverAsync(backupPath)` : restauration explicite après un échec d’initialisation, ou pour une base absente. Le backup est copié et validé sur un fichier temporaire (schéma de snapshots reconnu, y compris v5 et `SaveName`, intégrité et migrations sur la copie), puis chaque snapshot est relu avec les lectures applicatives existantes (`ListAsync`/`LoadAsync`) pour vérifier le JSON et les classes SQLite, notamment `SlotId` et `SaveName`. Une copie standalone n’est installée qu’après cette validation. La base courante et ses fichiers `-wal`, `-shm` et `-journal` sont préservés dans une quarantaine `.session.db.corrupt-*` ; une base saine ou active est refusée. Un backup invalide ne modifie pas la base d’origine et la source reste intacte. La récupération automatique utilise le même cœur de validation, mais uniquement avec le chemin explicite configuré ; elle ne retombe jamais sur une sauvegarde plus ancienne si une ligne du backup est invalide.
- `RecoveryBackupPath`, `RecoveredFromBackup`, `LastRecoveryQuarantinePath` et `LastRecoveryBackupError` exposent respectivement la source opt-in, la restauration effective, la quarantaine et le dernier avertissement de récupération ou de copie secondaire. Une base entièrement absente sans backup existant conserve le comportement normal de création d’une nouvelle base ; la première sauvegarde crée alors le backup explicite.
- `LoadAsync` : succès avec valeur nulle si absent ; erreur explicite si format inconnu ou contenu invalide. La surcharge `LoadAsync(snapshotId, slotId)` filtre `SnapshotId` et `SlotId` dans la même requête SQL.
- `LoadLatestAsync(sessionId)` et `ListAsync(sessionId)` conservent leurs signatures legacy et lisent le slot `default`. Les surcharges avec `SaveSlotId` filtrent explicitement la session et le slot ; `ListAsync(slotId)` décrit toutes les sessions d'un slot.
- `SessionResume.DecideAsync(store, slotId, ...)` filtre la liste par slot puis relit le `SnapshotId` exact avec le filtre `SnapshotId + SlotId` dans la même requête. Si la ligne change de slot entre ces deux lectures, le rechargement ne trouve rien et la reprise est refusée : elle ne peut pas basculer dans un autre slot. Les métadonnées de session, type, version, instant, horodatage, slot et nom sont également comparées avant de proposer la capture ; toute mutation de ces champs entre la liste et la relecture refuse donc la reprise. Les appels legacy de reprise restent sur `default` ; un slot vide donne `Fresh`, jamais une sauvegarde d'un autre slot.
- `ListAsync` décrit sans lire les payloads, du plus récent au plus ancien.
- Les classes de stockage SQLite sont vérifiées avec `typeof(...)` dans les requêtes de lecture. Une colonne attendue en `INTEGER`/`TEXT` mais contenant un autre type est refusée ; `UniverseContext NULL` reste valide. Le provider ne convertit donc pas silencieusement une ligne corrompue en une sauvegarde plausible, et les erreurs reviennent dans les `Result` de `LoadAsync`/`ListAsync`.
- `DisposeAsync` : attend les opérations en cours ; les suivantes reçoivent `persistence.store_closed`.
- Opérations sérialisées sur un thread de fond, une connexion SQLite par opération (pas de pooling : entre deux opérations, `session.db` + `-wal` sont complets et non verrouillés), erreurs du fournisseur converties en `Result`, annulation propagée sans rien écrire.

## 6. Transactions et intégrité

- Une sauvegarde = une seule transaction ; paramètres toujours liés, jamais de concaténation.
- Mode WAL, attente maximale de 5 secondes si un autre programme verrouille.
- Échec d'un writer testé : la transaction existante est **préservée** (le témoin écrit avant échec survit, celui d'après est annulé).
- Le contrôle `PRAGMA integrity_check` est exécuté à l'initialisation, avant migration ou passage en WAL ; une page de données corrompue est refusée avec `persistence.database_initialize_failed`. Les colonnes requises du schéma sont validées au même moment et après migration, avec la même règle dans `RecoverAsync` ; une base version courante incomplète est refusée sans modifier ses octets. La restauration explicite depuis un backup sain utilise `RecoverAsync` et préserve la base corrompue dans une quarantaine (§5.4). La récupération automatique opt-in utilise ce même chemin de validation ; la reconstruction sans backup reste hors périmètre.
- Les sauvegardes physiques utilisent `BackupAsync` : copie en ligne SQLite vers un nouveau fichier, sans écraser une destination existante. Quand le chemin de récupération est configuré, chaque sauvegarde ou renommage commité rafraîchit aussi ce backup par une copie SQLite cohérente validée sur temporaires. Copier directement `session.db` pendant une écriture, ou après un arrêt brutal sans `-wal`, reste déconseillé.

## 7. Tests (exigés, existants)

La suite complète après les derniers incréments comptait **1 486 tests verts en Debug et en Release** (mesure historique) ; la référence locale après le lot SYS-NPC du 2026-12-30 était de **1 778 tests verts en Debug et en Release**. Le lot de durcissement des relations existantes du 2026-12-30 porte la référence courante à **1 820 tests verts en Debug et en Release**, avec les builds Godot **0/0** et la campagne **16/16** ; Windows et la CI distante restent distincts. Les couvertures de cette couche sont notamment :

- migrations idempotentes, répétées, migration des bases versions 1 à 4, migration v3 → v4 vers `default` et v4 → v5 avec `SaveName` nul sans changement de payload, migration échouée sans perte, ouverture refusée d'une base plus récente ;
- métadonnées d'ARCH-001 §12 (SES-023) : migration 2 → 3 avec les valeurs par défaut (`unknown`, `legacy`, contexte nul), round-trip des trois champs, version de jeu vide refusée à la construction, statut d'intégrité inconnu refusé à la lecture (`persistence.unknown_integrity_status`), writer qui porte la version de jeu configurée ;
- sauvegarde puis relecture exacte ; identifiant déjà utilisé refusé ; payload non objet JSON refusé (écriture) ; payload corrompu détecté (lecture) ; version de snapshot inconnue refusée ;
- huit lignes altérées avec un mauvais type de stockage SQLite (`INTEGER`/`TEXT`/BLOB) : lecture refusée dans une `Result`, sans exception du provider ni conversion silencieuse ;
- rétention : limite des automatiques par session et slot, manuelles/décisives/checkpoints jamais supprimées, remplacement des plus anciennes sans effacer un autre slot ;
- slots : round-trip du `SlotId`, lectures/latest/list par slot, APIs legacy sur `default`, reprise isolée et slot vide sans fallback ; lecture par `(SnapshotId, SlotId)` qui refuse un identifiant connu dans un autre slot ;
- noms : validation des bornes et caractères de contrôle, round-trip facultatif sans modifier le payload, doublons autorisés, refus des valeurs SQLite invalides, renommage exact `(SnapshotId, SlotId)` sans changement du payload, conservation de la décision de reprise après un renommage déjà appliqué, et refus par `ResumeMetadataComparison_RefusesEveryChangedField` si le nom change entre la liste et la relecture ;
- listes : un `SessionId` vide est refusé avec `persistence.invalid_session_id` dans toutes les surcharges, tandis que `null` continue de lister toutes les sessions (`List_RejectsAnEmptySessionId`) ;
- sauvegardes physiques : `BackupAsync` produit une base réouvrable et indépendante, refuse une destination existante ou la source, et retourne un refus pour un parent invalide (`BackupAsync_*` dans `SqliteSessionSnapshotStoreTests`) ;
- intégrité : une page de données altérée avec schéma lisible est refusée à l'initialisation (`CrashResumeAdversarialTests.Initialize_RefusesCorruptedDataPagesInsteadOfAcceptingThem`) ;
- schéma incomplet : `DatabaseMigrationTests.CurrentSchemaWithMissingRequiredColumn_IsRefusedBeforeInitialization` refuse une version 5 sans `SaveName` avant WAL, conserve les octets et prouve ensuite `RecoverAsync` depuis un backup sain ;
- récupération explicite : `RecoveryAdversarialTests` prouve la restauration depuis un backup sain v5, la préservation de la base corrompue et de ses sidecars dans la quarantaine, le refus d’un backup invalide ou sans rapport sans modification de l’original, le refus d’un payload JSON invalide et d’un `SlotId` de classe SQLite non texte, et le refus de remplacer une base saine (6/6) ;
- récupération automatique opt-in : `AutomaticRecoveryTests` couvre la restauration d’une base corrompue ou absente depuis le chemin explicite, le rafraîchissement après sauvegarde et renommage, la conservation de l’ancien backup lors d’un échec secondaire, le refus d’une base plus récente, la préservation de la base corrompue si le backup est invalide et l’absence de fallback vers une ligne plus ancienne (10/10) ;
- accès avant initialisation ; opération après fermeture (`persistence.store_closed`) ; annulation sans écriture ;
- sauvegardes simultanées ; fermeture pendant des sauvegardes ; base verrouillée par un autre programme ;
- fixtures WAL + clés étrangères ; écriture qui échoue sans corrompre l'existant ;
- chaîne de session : capture → écriture → restauration → reprise (suites `SessionNeedsTests`, `FamilyRestoreTests`, `PersonalityHistoryRestoreTests`, `SessionCoordinatorTests`, …) ; premiers refus du parseur ; attente du résultat d'écriture ; première erreur conservée ; états `SaveFailed` et file vidée jusqu'à l'arrêt ;
- relations et liens familiaux : les tableaux immuables par défaut sont refusés dans les services avec des erreurs typées et sans mutation, dans les deux sens de stockage ; les contrats JSON valides et le bonus PNJ sur relations par défaut sont couverts ;
- chronologie des captures : `instant + temps en attente` est validé ensemble à la restauration, à l’écriture SQLite et à la lecture JSON ; une chronologie au-delà de `long.MaxValue` est refusée avant initialisation ou écriture, sans changer le format du payload ;
- captures décodées malformées : `RestoreSelected` refuse une liste d’entités, une entité, des composants ou un codec nuls avec `entity.restore_invalid_state`, sans exception échappée ni mutation du store ;
- planification régionale : `WorldRegionRestore.CreateGraph` applique la même validation structurelle aux captures décodées et retourne `entity.restore_invalid_state` au lieu de lever une `NullReferenceException` ;
- reprise après **arrêt brutal** : un store jamais fermé ne retient aucune connexion (chaque opération ferme la sienne) — une réouverture fraîche relit la sauvegarde (`ReopenWithoutDisposing_StillLoadsTheSavedSnapshot`, v1.1) ;
- capture en deux temps (SES-022) : l'encodage bloque en tâche de fond pendant que la simulation continue de tourner, deux sauvegardes s'écrivent dans leur ordre, un composant sans codec est refusé avec le même code `scheduler.capture_state_failed`, et le raw copy reste fidèle à l'état du moment même si le store bouge après (`RawCapture_KeepsTheStateAtCaptureTimeWhenTheStoreMovesOn`, `DeferredEncode_RunsOffTheLockWhileTheGameKeepsPlaying`, `SaveWithAComponentThatHasNoCodec_IsRefusedAndChangesNothing`).

Aucun test de la liste n'est plus en attente.

## 8. Limites connues et chantiers ouverts

1. **Champs d'ARCH-001 §12** : version du jeu, contexte d'univers et d'époque, statut d'intégrité sont écrits, lus et migrés (schéma v3, §3-§4). La configuration de production est centralisée dans `SqliteSessionCaptureWriter.ProductionGameVersion` (`0.1.0`, commit `003fbfa`) ; les writers Godot default et checkpoint utilisent cette constante et fournissent `EraId` comme contexte. Le câblage de production est livré (§8 bis et `docs/coordination-fin-moteur.md` §4.2).
2. **Versions de contenus** : implémentées dans `ContentCatalog.DefinitionVersions`, les captures et le writer. Les versions modifiées ou inconnues sont refusées ; un sous-ensemble legacy additif est mis à niveau à la reprise selon les règles testées de `SessionResume`. La convention de référence reste `docs/README.md`.
3. **Identité du joueur** : les nouvelles captures portent `character.player` sur l'entité. La reprise utilise cet identifiant stable. Une capture legacy sans marqueur n'est acceptée que si le nom legacy est unique ; la migration est persistée au prochain enregistrement. Un nom absent ou ambigu est refusé, jamais deviné.
4. **Slots, historique et checkpoint dans Godot** : le socle v5, les APIs par slot et nommées, le type `Checkpoint`, les workflows F5/F6/F7 et la sélection de reprise par slot sont implémentés et testés headless. La validation humaine du parcours joueur reste ouverte ; `Decisive` ne vaut pas validation d'un workflow joueur complet.
5. **Comparaison des métadonnées de reprise** : la liste et la relecture comparent l'identité, la session, le type, le format, l'instant, l'horodatage, le slot et le nom. Le défaut du 2026-12-30, qui ignorait `Name`, est corrigé et couvert par le test adversarial. `GameVersion`, `UniverseContext` et `IntegrityStatus` n'en font pas partie. **Arbitrage du 2026-12-30 :** la limite est conservée et le contrat `SnapshotInfo` n'est pas étendu ; aucun chemin public de mise à jour de ces champs n'a été identifié. Toute extension future devra être explicitée et couverte par des tests adversariaux.

**Point résolu — capture en deux temps (SES-022)** : la copie brute sous lock mesure 10,8 ms à 10 000 entités (0,05 ms à 100), l'encodage se fait hors lock dans la chaîne d'écriture (ARCH-007 §3.3 et §5) ; le budget de tick reste 4 ms. Ce point n'est plus un chantier ouvert.

**Point livré — récupération après corruption** : `RecoverAsync` restaure un backup sain avec quarantaine et tests adversariaux (`RecoveryAdversarialTests`, 6/6), après validation applicative de tous les snapshots. L’initialisation refuse aussi une base version courante avec une colonne requise absente, sans la rendre irrécupérable. La récupération automatique opt-in et son rafraîchissement après écriture sont livrés avec `AutomaticRecoveryTests` (10/10), l’option Godot `--recovery-backup` et les avertissements hôte ; Windows et la CI distante restent à valider.

## 8 bis. Câblage de l'hôte (sauvegardes à cadence et à la fermeture)

Analyse d'impact avant le code, parce que ce qui touche au démarrage touche à tout.

**Ce que l'hôte fait maintenant** (`godot/Main.Saves.cs`, appelé depuis
`InitializeAsync`) :

1. au démarrage, ouvre `user://saves/session.db` (`SqliteSessionSnapshotStore`,
   cinq sauvegardes automatiques gardées) et en construit l'écrivain
   (`SqliteSessionCaptureWriter`, version de jeu `ProductionGameVersion`, `0.1.0`) ;
   l'option opt-in `--recovery-backup <chemin>` (ou `--recovery-backup=<chemin>`)
   fournit le seul chemin de backup de récupération, sans fichier deviné ;
2. passe à la session des `SessionSaveOptions` avec une cadence de vingt secondes
   de temps de jeu ;
3. à la demande de fermeture de la fenêtre, appelle `SaveAndStopAsync`, journalise
   le résultat, ferme la base, puis quitte.

Avec `--recovery-backup`, le store utilise la même validation sur copie que
`RecoverAsync` au démarrage et rafraîchit ce backup après chaque écriture. La
restauration journalise le chemin du backup et la quarantaine ; l'avis joueur indique
que la base corrompue a été restaurée. Si la base est corrompue et qu'aucun backup
valide n'est disponible, l'hôte journalise `persistence.automatic_recovery_failed`,
conserve `indisponible (persistence.automatic_recovery_failed)` et « la partie continue sans sauvegarde » dans le statut, puis joue sans sauvegarde.
Un échec de rafraîchissement secondaire est journalisé et reste affiché dans la ligne
de sauvegarde, sans transformer une sauvegarde principale commitée en échec. Les hooks
avec bases isolées refusent cette option pour ne jamais toucher au backup du joueur.

**Évolution v5 :** l'analyse initiale du câblage hôte a ensuite été prolongée par les
slots, le checkpoint et les noms. `SessionSaveOptions`, `ISessionCaptureWriter` et le cycle de
`SessionCoordinator` conservent leurs contrats legacy ; `INamedSessionCaptureWriter` et
`SaveNamedAsync` ajoutent le chemin nommé sans le supprimer. `SqliteSessionSnapshotStore`,
`SqliteSessionCaptureWriter`, `SqliteSessionLoader` et `SessionResume` ont des
surcharges par slot, tandis que leurs appels legacy restent sur `default`. Le code
hôte utilise `SaveSlotId.Default` pour les écritures legacy et la reprise non interactive,
le slot `checkpoint` pour F6 et un nom explicite pour F5. F7 renomme exactement une ligne
historique sans changer le payload. Le panneau de reprise appelle `SessionResume.DecideAsync`
avec le slot choisi, sans fallback. Les hooks nommé, checkpoint et slots utilisent des bases
isolées même avec `--no-saves` ; la validation humaine Windows de ce parcours reste ouverte.

**Décisions prises à ce niveau, et pourquoi** :

| Décision | Raison |
|---|---|
| Une base qui ne s'ouvre pas n'empêche pas de jouer | Un jeu qui ne peut pas sauvegarder reste un jeu ; il le dit une fois et continue. La session est alors créée sans options de sauvegarde, et un `SaveAsync` refuse par `session.saves_not_configured`. |
| La fermeture sauvegarde puis quitte, même si la sauvegarde est refusée | Un joueur qui demande à quitter ne doit pas être piégé par un disque plein. Le refus est écrit dans le journal avec son code et son message, et la partie n'est pas enregistrée : c'est dit, pas caché. |
| La cadence est de vingt secondes de temps de jeu | Assez court pour qu'une reprise perde peu, assez long pour ne pas écrire en boucle ; la rétention en garde cinq, donc environ cent secondes d'historique. |
| La capture d'une fermeture dit `Paused` | La sauvegarde précède l'arrêt, par construction. La restauration active ensuite la session en `Running` selon ARCH-005 §9.2 ; l'état `Paused` de la capture ne demande pas une reprise manuelle. |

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
| Le joueur est retrouvé par `PlayerCharacter` (`character.player`) | Le marqueur est un composant capturé avec le store ; l'identifiant `EntityId` reste stable même si deux personnages portent le même nom. |
| Une sauvegarde legacy sans marqueur utilise le nom unique | Le fallback est explicite (`PlayerOrLegacyName`) et ne s'applique que si aucun marqueur n'existe. Le nom exact unique est migré au prochain enregistrement ; un nom absent ou ambigu (`character.name_ambiguous`) est refusé. |
| Le camp est retrouvé par `DefinitionId`, avec fallback legacy `Zones.Named` | Les nouvelles zones portent leur définition ; les anciennes zones sans estampille restent lisibles par leur nom stable. |
| Une reprise qui ne trouve pas le joueur ou le camp arrête le démarrage avec un message qui dit de relancer avec `--new-game` | Reconstruire une partie neuve après une restauration à moitié adoptée demanderait de remplacer le store et les systèmes en cours de démarrage : trop de chemins pour un cas qui suppose une sauvegarde complète mais sans joueur. Refuser nettement vaut mieux que deviner. |
| L'avis « Partie reprise, sauvegarde du ... » s'efface, le statut garde `Origine : partie reprise` | Le joueur voit d'où il repart sans qu'on lui prenne l'écran. |

## 9. Critères d'acceptation

1. ✅ Persistence compile sous net10.0 sans dépendance Godot ; Simulation ne référence pas Persistence.
2. ✅ Migrations transactionnelles et idempotentes ; base plus récente refusée.
3. ✅ Une sauvegarde est écrite entièrement ou pas du tout, et n'en remplace aucune autre.
4. ✅ Versions inconnues refusées explicitement, payload illisible refusé des deux côtés.
5. ✅ Gate Release + Debug verte sur Linux (**1 486 tests** à ce lot historique ; référence locale courante **1 820 tests** après le durcissement des relations existantes) — à relancer sur Windows au moment de la validation.
6. ✅ Documentation : ce document distingue le stockage d'un payload de la sauvegarde complète du monde.
7. ✅ Reprise après arrêt brutal testée automatiquement (§7).
8. ⬜ Validation du porteur du projet sur ce document (Statut `Proposé` → `Validé`).
