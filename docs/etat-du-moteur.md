# Où en est le moteur

**État de revue : 2026-12-30, durcissement des relations existantes et optimisations des parcours dirigés.** Branche `main`, base `6f72169` ; le lot courant est validé localement et Windows/CI distante restent distincts.
Les chiffres ci-dessous sont mesurés sur le dépôt local ; ils ne valent pas validation Windows. Les runs CI sont tracés séparément et aucun run distant ne valide cet état de travail.

## 1. Ce qui tourne, module par module

| Module | Taille relevée | Ce qu'il porte |
|---|---:|---|
| `Libert.Core` | 1 175 lignes, 24 fichiers | Identifiants, entités/composants, résultats, erreurs, événements, temps, contrats d'activités et contexte de thread. |
| `Libert.Simulation` | 3 535 lignes, 41 fichiers | Horloge, boucle, ordonnanceur, sessions, sauvegarde, aléatoire, capture et restauration. |
| `Libert.AI` | 1 049 lignes, 10 fichiers | Besoins, santé, errance, vieillissement, météo, incidents et intérêt spatial. |
| `Libert.Characters` | 4 519 lignes, 61 fichiers | Identité, joueur persistant, apparence, attributs, compétences, personnalité, lignée, familles, relations et métiers. |
| `Libert.World` | 2 200 lignes, 28 fichiers | Positions, échelles exactes, zones, régions, collisions et codecs. |
| `Libert.Economy` | 559 lignes, 8 fichiers | Stocks, échanges, gisements et repousse. |
| `Libert.Content` | 2 519 lignes, 17 fichiers | Documents versionnés, catalogue, validation, métadonnées, éditeur et vocabulaire. |
| `Libert.Persistence` | 1 432 lignes, 7 fichiers | SQLite v5, migrations, snapshots, slots, noms facultatifs et rétention. |
| `Libert.Composition` | 2 897 lignes, 11 fichiers | Codecs, payload, écritures/lectures SQLite, reprise par slot, création transactionnelle, restauration partielle et streaming dynamique. |
| `godot/` (hôte) | 10 058 lignes, 40 fichiers | Scène, HUD, vues 2D/3D, éditeur, sauvegardes nommées, reprise, streaming, slots, historique et hooks. |

Les nombres de lignes sont un instantané de revue, pas une métrique de qualité. Les fichiers de tests et les outils ne sont pas inclus dans ces totaux.

## 2. Ce qui est prouvé par exécution

### Suite .NET

**1 820 tests réussis en Debug et 1 820 en Release**, 0 échec et 0 test ignoré (exécutions séquentielles des 11 projets après le durcissement des relations existantes du 2026-12-30) :

| Suite | Tests |
|---|---:|
| `Libert.Core.Tests` | 111 |
| `Libert.Simulation.Tests` | 317 |
| `Libert.Characters.Tests` | 210 |
| `Libert.Persistence.Tests` | 117 |
| `Libert.Content.Tests` | 285 |
| `Libert.World.Tests` | 146 |
| `Libert.Economy.Tests` | 61 |
| `Libert.AI.Tests` | 157 |
| `Libert.Composition.Tests` | 251 |
| `Libert.Robustness.Tests` | 157 |
| `Libert.HookCampaign.Tests` | 8 |
| **Total** | **1 820** |

Preuves du lot courant : `/tmp/libert-relations-final-solution-{Debug,Release}.log`. Les preuves `/tmp/libert-codec-final2-gates-{Debug,Release}-*.log` et `/tmp/libert-codec-final2-gates-summary.txt` restent historiques. Ces runs locaux sont distincts de la validation Windows et d'un éventuel run CI distant. Les totaux SYS-NPC et des lots précédents ci-dessous restent des mesures historiques.

### Godot et hooks

- Builds Godot `Debug` et `Release` rejoués après le durcissement des relations : **0 avertissement, 0 erreur** (`/tmp/libert-relations-final-godot-{Debug,Release}.log`).
- Campagne `HookCampaign` rejouée avec Godot 4.8 .NET : **16/16 hooks verts** — collision, transition, activité, apparence, économie, testament, événements, éditeur, monde, reprise, checkpoint, slots, sauvegardes nommées, longue course, multi-mondes et changement de monde joueur (`/tmp/libert-relations-final-campaign.log`).
- Hook social : **10/10 vérifications**.
- Hook de reprise : **RÉUSSI, 2 vérifications** ; reprise portée également **RÉUSSI**.
- Hook activité : **5/5 vérifications** — refus hors portée, ramassage, entrée en salle, dépôt et nouveau ramassage.
- Reprise avec `--dynamic-world` : **RÉUSSI, 2 vérifications** ; le streaming conserve l'archive complète et restaure la projection.
- Hook multi-mondes : **24/24 vérifications** en modes normal et `--dynamic-world`, avec un seul monde avancé et les horloges en veille conservées.
- Hook joueur `--world-switch-test` : **47/47 vérifications** en modes normal et `--dynamic-world`, couvrant F8, la création et la bascule, les vues 2D et la salle 3D réattachées, F5/F6/F7 dans les slots dédiés et l’absence de sauvegarde implicite. Le panneau est aussi contrôlé visuellement sous Xvfb, sans fuite RID/ObjectDB à la sortie.
- Les hooks `--transition-test` et `--view-benchmark` sont verts ; les passes Xvfb et headless du benchmark de vue sortent **0**.
- Les hooks de test utilisent des bases isolées ou `--no-saves` ; ils n'écrivent pas dans la sauvegarde du joueur.

### Nouveaux contrats de cette passe

- **Codecs stricts sans migration de format** : les codecs de session et les codecs autonomes d’objectif du lot conservent leurs clés et leurs formes JSON valides. `ComponentCodecJson` utilise `JsonDocument` avec des validateurs à masque borné : `HasClosedProperties` pour les objets fermés et `HasOnlyProperties` pour les champs facultatifs. Les doublons, champs inconnus, entrées malformées et valeurs hors domaine sont refusés par les validateurs. `SessionCodecHardeningTests`, `NpcObjectiveCodecHardeningTests` et `CodecHardeningTests` couvrent les round-trips, les objets imbriqués et les entrées adversariales. Les champs facultatifs legacy de `Zone` (`blocksMovement`, `terrain`, `worldUnitsPerCell`) restent lisibles.
- **Chemins rapides mesurés** : lecture du walker en une passe, écritures directes des identifiants ASCII/GUID sûrs pour `character.occupation` et `world.carried_by`, et passage des `JsonElement`/`JsonObject` internes entre les codecs d’objectif pour éviter un second parsing. Le benchmark ciblé `dotnet run --project benchmarks/Libert.Benchmarks -c Release -- --session-codecs` mesure chaque lecture et écriture ; les médianes de trois runs donnent notamment walker lecture **2,5 → 1,7 µs/op**, occupation écriture **0,7 → 0,2 µs/op**, carried-by écriture **0,8 → 0,1 µs/op**, état d’objectif lecture **14,4 → 7,3 µs/op** et écriture **12,4 → 3,5 µs/op**.
- **Restauration moins coûteuse** : `EntityStoreSystem.ValidateExisting` compare d’abord les JSON canoniques produits par les codecs et ne parse que si les chaînes diffèrent ; `JsonNode.DeepEquals` reste le repli pour un codec tiers ou une formatage différent. Les tests prouvent qu’un JSON équivalent avec un autre formatage est accepté et qu’une vraie divergence est refusée sans mutation.
- **Relations existantes consolidées, sans historique inventé** : `EntityStore.FindUniqueByDefinition` met en cache la résolution unique d’une définition et son index est invalidé à chaque mutation de `StateVersion`. `NpcRelationBonus` utilise cet index ; les cibles absentes ou ambiguës donnent toujours aucun bonus. `Allies` et `ConflictPartners` construisent les ensembles sortants/entrants une fois et conservent l’ordre de création. L’historique relationnel, la confiance et la réputation restent des arbitrages séparés, non validés par ce lot.
- **Relations dirigées et familiales durcies (lot courant)** : `Relations.Outgoing`, les lectures d’alliances et de conflits refusent un `ImmutableArray` par défaut avec `character.relations_invalid`, `family.alliances_invalid` ou `family.conflicts_invalid`, sans mutation du store. Les cinq cas adversariaux de tableaux par défaut, y compris la liaison familiale distante, sont rouges sur `6f72169` puis verts ; le retrait des doublons corrompus et le bonus PNJ nul sur relations par défaut sont aussi couverts. Les clés et les formes JSON valides ne changent pas, et aucun historique relationnel, de confiance ou de réputation n’est ajouté. Preuves `/tmp/libert-relations-hardening-red-expanded.log`, `/tmp/libert-relations-final-targeted.log` et `/tmp/libert-relation-bonus-targeted.log`.
- **Mesures des parcours relations dirigées (lot courant)** : à 256 liens, médianes de trois processus Release — lecture d’un lien présent **9,083 → 6,301 µs/op** et **96 → 0 octet/op**, doublon à ajouter **12,113 → 7,946 µs/op**, retrait absent **28,707 → 7,262 µs/op** et **7 408 → 1 080 octets/op**, retrait réel **27,985 → 13,642 µs/op** et **6 328 → 6 168 octets/op**. Préparation hors mesure, 15 itérations après 5 warmups par processus ; ce sont des microbenchmarks locaux, pas des seuils de test. Preuve complète `/tmp/libert-relations-bench-final-summary.txt`.
- **Mesures locales du lot relations/codecs précédent** : restauration d’une capture identique à 10 000 composants : **18 368,2 µs avant**, **5 172,5–5 894,0 µs après** sur les runs finaux (médianes, environ **68–72 % de moins**). Bonus de relation répété après warmup à 10 002 entités : **252,7 µs avant**, **0,4–0,5 µs après** ; le premier appel après mutation reconstruit l’index. Preuves de référence `/tmp/libert-codec-bench-before.log` et `/tmp/libert-relation-bench-before.log`, mesures finales `/tmp/libert-final-hardening-bench.log` et `/tmp/libert-final-hardening-bench-2.log`. Ces mesures ne sont pas des seuils de test et ne valident pas le matériel Windows.

- **SYS-NPC — socle vertical livré** : `NpcObjectiveSystem` conserve les états legacy et utilise le chemin canonique pour les entités marquées `NpcCanonicalSimulation`. L'horloge canonique avance de **60 ticks logiques par seconde** ; les niveaux legacy sont `Detailed` = 1 tick, `Intermediate` = 4 ticks et `Aggregated` = 60 ticks. Les tests vérifient la parité d'état, de mémoire et de carrière après la même durée logique, ainsi que l'absence d'accumulation pendant un gel. Les restes temporels et les objectifs sont restaurés sans divergence.
- **Mesures du lot codecs de session** : les médianes avant/après sont consignées dans `/tmp/libert-session-codec-final-expanded-summary.txt`, avec les runs `/tmp/libert-session-codec-expanded-before-{1..3}.log` et `/tmp/libert-session-codec-final-expanded-after-{1..3}.log`. Un contrôle d’allocation local sur le code final mesure aussi `world.location` **624 → 144 octets/lecture**, `ai.walker` **1 208 → 264** et `character.parentage` **1 704 → 688** (`/tmp/codecalloc-final-{before,current}.log`). Ce sont des microbenchmarks locaux, pas des seuils de test ni une validation du matériel Windows.
- **Mémoire et carrière persistantes** : `NpcMemory` est append-only ; le classement conserve au plus 16 habitudes, avec une fenêtre de 3 600 ticks, des valeurs d'importance/utilité bornées à 0..100 (défaut 50) et un score déterministe tenant compte de la récence et des relations. `CareerProgress` conserve l'XP par métier, sans confondre `Occupation` et `SkillSet`. L'arbitrage **`link_harvest`** appelle `CareerProgression.CompleteWork` après une récolte validée dans la transaction atomique existante ; une carrière corrompue produit `character.career_invalid` et annule prise, stock et version de store.
- **Provenance et restauration** : les codecs `ai.npc_canonical_simulation`, `ai.npc_memory` et `character.career_progress` sont enregistrés dans `SessionCodecs.Build()`. Les captures neuves portent `npcSimulationVersion = 1`; une capture legacy non marquée reste non marquée et n'est pas rétrofittée. `ToJson` refuse une version non positive et `SessionCoordinator.Opening` retourne `session.invalid_capture` avant initialisation pour une version `<= 0`.
- `PlayerCharacter` et son codec `character.player` sont inclus dans `SessionCodecs`.
- La création du joueur est transactionnelle et porte l'identifiant stable dans la capture.
- La reprise moderne utilise le marqueur, même avec deux personnages portant le même nom.
- Une sauvegarde legacy sans marqueur est lue uniquement avec un nom exact unique, puis migrée ; un nom absent ou ambigu est refusé.
- Les trois scénarios SQLite de `PlayerIdentityRestoreTests` couvrent ces cas, y compris une nouvelle sauvegarde après migration.
- Le schéma SQLite v5 ajoute le nom facultatif `SaveName` sans changer les payloads ; la migration v4 conserve les lignes et leurs slots, et les tests couvrent la rétention par slot et la conservation des checkpoints.
- `SaveName`, `INamedSessionCaptureWriter`, `SaveNamedAsync` et `RenameAsync` transportent un libellé sans en faire une identité : noms dupliqués autorisés, refus des noms invalides et renommage exact `(SnapshotId, SlotId)` sans changer le payload. Une reprise lancée après le renommage conserve sa décision ; une mutation du nom entre la liste et la relecture est désormais refusée.
- `ActivityDefinition`, `ActivityContext` et `ActivityResult` sont des contrats Core purs, avec cinq tests et l'ADR-0009 ; aucune activité par données n'est branchée.
- Le parseur de capture refuse désormais les champs d'enveloppe JSON inconnus à la racine, sur une entité et sur un composant, avec trois cas de non-régression et aucune écriture partielle.
- La lecture SQLite vérifie les classes de stockage avec `typeof(...)` : huit lignes altérées sont refusées dans une `Result`, sans conversion implicite ; `UniverseContext NULL` et les migrations legacy restent valides.
- Les listes de snapshots refusent un `SessionId` vide avec `persistence.invalid_session_id`, comme les autres lectures par session ; `null` continue de désigner toutes les sessions.
- `BackupAsync` produit une copie SQLite en ligne réouvrable et indépendante, refuse une destination existante ou la base source, et ne laisse pas de destination partielle en cas d’échec.
- La récupération automatique SQLite est opt-in avec `--recovery-backup` : une copie cohérente validée est rafraîchie après chaque sauvegarde ou renommage, la quarantaine est conservée et aucun fallback silencieux vers une sauvegarde plus ancienne n’est possible. Sans backup valide, Godot continue sans sauvegarde avec avertissement ; les dix tests `AutomaticRecoveryTests` sont verts.
- `EntityStoreSystem.EncodeSelectedState` encode un fragment validé et `DynamicRegionStreamer.CaptureActiveState` produit la projection du focus sans modifier le store actif. `CaptureState` conserve l’archive complète, y compris les entités gelées.
- Les budgets atomiques optionnels conservent la projection précédente lors d’un report. Les tests asynchrones couvrent le report d’une préparation terminée, son retry sans doublon de worker et son remplacement explicite par un focus plus récent, sans commit partiel.
- `DynamicRegionStreamer` expose `GetResourceNodeProjectionState(s)` et `ResourceNodeProjectionState` (`Missing`, `Active`, `Archived`, `PendingLoad`, `PendingUnload`) dans ARCH-010. Ces états sont des previews en lecture seule, sans composant ni codec persisté. Quatre scénarios ciblés couvrent la transition asynchrone bloquée, les préparations obsolètes, la récolte à zéro, la repousse active, l’archive figée et le focus explicite.
- Le workflow Godot F6 écrit des checkpoints dans le slot dédié `checkpoint` via `HostSessionCaptureWriter`, sans remplacer le slot `default`. Le hook `--checkpoint-test` utilise une base isolée, vérifie deux checkpoints distincts, les lectures croisées refusées, la version de production et la restauration ; la campagne compte **13/13 hooks**.
- Le panneau de reprise permet de choisir exactement `default`, `checkpoint` ou un identifiant explicite validé par `SaveSlotId`, sans fallback vers un autre slot. Le hook `--slots-test` utilise `user://test/slots-test.db` et passe **20 vérifications** sur le panneau, la déduplication, les identifiants invalides et les refus adversariaux.
- F5 ouvre le dialogue de nom et écrit une sauvegarde manuelle nommée dans le slot du monde actif : `default` pour les workflows legacy/diagnostics, `world-{SessionId:D}` pour le parcours joueur. F7 lit l’historique des slots connus/recherchés, inclut les slots actifs et renomme exactement une ligne. Le hook `--named-saves-test` passe **21 vérifications** en modes normal et `--dynamic-world`, sur `user://test/named-saves-test.db`, sans ouvrir la base du joueur.
- Les tests adversaires `EntityCaptureSelectionAdversarialTests` refusent les captures décodées malformées et convertissent les erreurs de codec en `Result`, sans fragment illisible ni exception échappée. Une exception levée par `codec.Read` pendant `ReadCapturedState` ou `RestoreState`, ou par `codec.Write` lors de la comparaison d’une entité existante dans `RestoreSelected`, est convertie en `entity.restore_invalid_state`, sans écriture partielle.
- Les métadonnées d’une entrée de codec fournie par une capture décodée peuvent également lever une exception. `RestoreSelected` et `WorldRegionRestore.CreateGraph` convertissent désormais ces échecs en `entity.restore_invalid_state`, avant toute mutation. Deux tests adversariaux passent du rouge (`InvalidOperationException`) au vert ; les gates de ce correctif étaient **1 486/1 486** en Debug et Release, Godot **0/0**, campagne **13/13** et reprise dynamique **2 vérifications**.
- L’initialisation exécute `PRAGMA integrity_check` avant migration ou passage en WAL ; une page de données corrompue est refusée avec `persistence.database_initialize_failed`. La récupération automatique après corruption est désormais livrée en opt-in avec backup explicite, validation sur copie et quarantaine ; sans backup valide, l’hôte continue sans sauvegarde avec avertissement.
- La reprise par slot relit le snapshot avec `SnapshotId + SlotId` dans une même requête SQL ; un identifiant connu mais rattaché à un autre slot est refusé, sans fallback. Les métadonnées lues, `Name` compris, sont comparées à celles de la liste pour refuser toute mutation de ces champs entre les deux.
- L’initialisation de restauration refuse déjà `LastCompletedTickIndex == long.MaxValue`, ce qui protège le calcul `index + 1` de `PrepareFromCaptureAsync` ; ce garde ne révèle pas de second défaut confirmé.
- Le correctif de `SimulationLoop.Update` retourne `simulation_loop.tick_index_overflow` au lieu de lever `OverflowException` lorsque `initialTickIndex == long.MaxValue` avec un tick en attente, sans exécuter le tick, avancer l’index ou consommer le temps en attente. Le test adverse a reproduit l’exception puis passe ; `SimulationLoopTests` compte **23/23**. Ce correctif est publié dans `6cabc6a`.
- La validation de la chronologie des captures refuse désormais `instant + pending + fraction > long.MaxValue` à la restauration, à l’écriture SQLite et à la lecture JSON. Les tests adversariaux ont reproduit l’acceptation du writer/parseur et l’erreur générique de restauration, puis passent ; les gates de ce correctif étaient **1 482/1 482** en Debug et Release, Godot **0/0** et campagne **13/13**. Le format du payload et `SnapshotInfo` restent inchangés.
- Les captures décodées malformées sont refusées par `RestoreSelected` avec `entity.restore_invalid_state` lorsque la liste d’entités, une entité, des composants ou un codec est nul ; aucune exception ne s’échappe et le store reste inchangé. Preuve rouge/verte dans `/tmp/libert-decoded-structure-red.log` et `/tmp/libert-decoded-structure-green.log`.
- La planification régionale `WorldRegionRestore.CreateGraph` applique la même validation structurelle aux captures décodées : une liste, une entité, des composants ou un codec nul retourne `entity.restore_invalid_state`, sans exception échappée ni mutation. Preuve rouge/verte dans `/tmp/libert-region-decoded-red.log` et `/tmp/libert-region-decoded-green.log`.

- **Invariant du coordinateur multi-mondes durci** : une session enregistrée appartient à un seul `WorldCoordinator`. Les reprises, updates, initialisations, arrêts et `SaveAndStopAsync` directs retournent `session.coordinator_owned` ; un second coordinateur refuse le rattachement avec `world.already_registered`. Les sauvegardes explicites et la pause restent disponibles, car elles ne peuvent pas créer un second monde exécutant. Quatre tests de non-régression couvrent ces contournements et le changement de monde après pause. Preuves : `/tmp/libert-coordinator-ownership-red.log` et `/tmp/libert-coordinator-final-*.log` ; gates de ce lot **1 516/1 516** en Debug et Release, Godot **0/0**, campagne **14/14**, multi-mondes **24/24** en normal et dynamique, reprise dynamique **2/2**.

- **Validation du schéma SQLite à l’initialisation** : une base marquée version courante mais avec une colonne obligatoire absente était acceptée, puis ses lectures/écritures échouaient et `RecoverAsync` restait bloqué. Le schéma requis est maintenant validé avant migration/WAL et après migration ; la même règle est partagée avec la validation des backups. Le test rouge `/tmp/libert-schema-missing-column-red.log` devient vert dans `/tmp/libert-schema-missing-column-green-2.log`, avec octets inchangés sur refus et restauration depuis un backup sain. Gates de ce lot : **1 517/1 517** en Debug et Release, persistance **107/107**, Godot **0/0**, campagne **14/14**, reprises dynamiques **2/2** et multi-mondes **24/24**. À ce lot historique, la récupération automatique était hors périmètre ; le relais courant la livre désormais en opt-in.
- **Annulation de l’arrêt du scheduler** : `StopAsync` laissait `OperationCanceledException` s’échapper entre deux systèmes. Le contrat arbitré est désormais de poursuivre le cleanup avec `CancellationToken.None`, puis de retourner `scheduler.stop_cancelled`, sans exception échappée. Le test rouge `/tmp/libert-scheduler-stop-cancel-contract-red.log` devient vert (`/tmp/libert-scheduler-stop-cancel-contract-green.log`) et vérifie les deux arrêts, le token neutre et l’absence de faux échec. Gates de ce lot : **1 518/1 518** en Debug et Release, Simulation **296/296**, Composition **203/203**, Godot **0/0**, campagne **14/14**, reprises dynamiques **2/2** et multi-mondes **24/24**.
- **Routage et traçabilité de `SetSpeed`** : le test rouge `/tmp/libert-set-speed-ownership-red.log` prouvait qu’un appel direct changeait le facteur d’une session enregistrée (1× → 5×). `SetSpeed` retourne désormais un `Result`, refuse `session.coordinator_owned`, et `WorldCoordinator.SetSpeed`/`SetActiveSpeed` routent les changements. `SpeedChangeTrace` conserve au maximum 400 entrées structurées, sans entrée pour un refus ou un facteur inchangé. Tests verts `/tmp/libert-set-speed-green.log` ; gates **1 520/1 520** en Debug et Release, Simulation **298/298**, Composition **203/203**, Godot **0/0**, campagne **14/14**, reprises dynamiques **2/2** et multi-mondes **24/24**.

### Fondations transverses — preuves du 2026-12-30

- Huit tests ont été ajoutés : isolation d’une session en pause, 10 000 ticks avec horloge et index exacts, 10 000 échanges alternés, 10 000 join/leave sans dérive, contrôle des dépendances Core/Simulation, et trois reproductions adversariales des échanges.
- L’audit statique des références de projets ne trouve ni cycle ni dépendance Godot/SQLite/Composition dans Core ou Simulation. Le test `CoreAndSimulation_DoNotReferencePersistenceOrGodot` verrouille les références d’assembly ; il ne remplace pas la revue des contrats publics.
- `Stocks` refuse maintenant un stock existant malformé (`economy.stock_invalid`) avant lecture, ajout ou retrait. `Trades.Give` prévalide aussi le destinataire et son débordement avant toute écriture ; un repli exact conserve le snapshot du donneur en cas d’échec inattendu.
- Preuves rouge/verte des trois correctifs d’échange : `/tmp/libert-trade-rollback-red.log` → `/tmp/libert-trade-rollback-green.log`, `/tmp/libert-trade-malformed-red.log` → `/tmp/libert-trade-adversarial-green.log`. Les gates finaux sont consignés dans `/tmp/libert-foundations-final2-*.log`.
- Les runs GitHub **#80 / 52974782953** (CI) et **#2 / 52974782897** (hooks) sont **Success** sur la branche temporaire `ci/validation-socle-20261230`, commit `39e61f4`. Ils ne valident pas le commit de fondations `1f4a476`, qui n’a pas encore de run CI.

## 3. Ce qui n'est pas prouvé

- **Windows** : rendu, fenêtre, panneau et reprise sur une vraie configuration Windows restent à valider. La checklist est `docs/verification-windows.md`.
- **CI distante et Windows** : les runs temporaires `#80` et `#2` sont verts sur `39e61f4`, mais ils sont historiques et ne valident pas le lot courant. Aucun run CI distant n'est revendiqué pour ce lot ; la validation Windows sur configuration réelle reste ouverte.
- **Performances de streaming** : les tests prouvent la correction de la projection et des reports atomiques, pas un seuil hard validé. Les benchmarks .NET et `--view-benchmark` mesurent les transitions et le LOD ; leur calibration sur le matériel cible reste ouverte.
- **Contenu et systèmes de jeu** : les écarts de maladies, combat, transport, apprentissage, magie, institutions, économie avancée, etc. restent ceux de la matrice ; ils ne sont pas déclarés terminés par la verte des tests.

## 4. Dettes et limites réelles

| Sujet | État à cette revue |
|---|---|
| Identité du joueur | **Corrigé** : marqueur persistant et identifiant stable ; fallback legacy strict et migration explicitement testée. |
| Camp | Retrouvé par `DefinitionId`, avec fallback legacy par nom ; une zone absente ou ambiguë reste un refus de démarrage. |
| Sauvegarde | SQLite v5, slots, checkpoint et noms facultatifs sont implémentés avec migrations, rétention isolée, validation des colonnes requises à l’initialisation et reprise par slot ; les APIs legacy restent sur `default`. F5, F6, F7 et la sélection de reprise sont livrés avec `ProductionGameVersion` et des hooks isolés. La validation humaine Windows du parcours reste ouverte. |
| Activités | Les contrats `ActivityDefinition`, `ActivityContext` et `ActivityResult` sont implémentés dans `Libert.Core` avec l'ADR-0009 `Accepté`. L'exécuteur opt-in `ContentActivityExecutor` couvre `harvest`, `assign_job` et `add_stock`, avec rollback atomique ; le branchement runtime générique reste ouvert. |
| SYS-NPC | **Vertical slice livrée** : objectifs canoniques, trois niveaux, mémoire et carrière persistants, migration explicite et parité après restauration testées. Le branchement générique des activités et les validations Windows/CI distante restent ouverts ; ce socle ne vaut pas validation canonique globale. |
| Streaming dynamique | `DynamicRegionStreamer` charge/décharge les régions autour du focus et préserve l'archive. Godot l'active manuellement avec `--dynamic-world`, pas par défaut. Les budgets atomiques optionnels et le LOD de présentation sont implémentés avec mesures ; la calibration des seuils hard sur machine cible reste ouverte. Le gel des zones lointaines est arbitré et conservé, sans rattrapage. |
| Capture/restauration | La capture complète et la restauration partielle par région sont testées. L’API de projection en lecture seule des `ResourceNode` est livrée dans ARCH-010 ; la calibration des budgets de transition sur machine cible reste un chantier distinct. Le gel des zones lointaines est arbitré et conservé. Le chargement asynchrone des scènes Godot n’est pas décidé. |
| Multi-mondes | L’invariant d’un seul monde exécutant par `WorldCoordinator` est prouvé, y compris contre les appels directs de cycle de vie et le double rattachement. Le parcours joueur F8 est livré : création et bascule explicite, monde en pause en mémoire, vues réattachées, slots dédiés et absence de sauvegarde implicite. |
| Métadonnées de reprise | `Name` est comparé entre la liste et la relecture. La limite de `GameVersion`, `UniverseContext` et `IntegrityStatus` est documentée et conservée (arbitrage du 2026-12-30), sans extension du contrat `SnapshotInfo`. |
| Fichiers longs | Plusieurs fichiers restent au-dessus de 300 lignes ; leur réduction est une dette de lisibilité, pas un blocage fonctionnel démontré. |
| Validation humaine | Windows, assets/licences et arbitrages `Proposée`/`À confirmer`/`Ouverte` restent ouverts. |

## 5. Ordre des prochains chantiers, sans nouveau contenu

1. **Finaliser les validations de porteur restantes** : ADR-0009 est `Accepté` pour les contrats minimaux. Les workflows Godot du checkpoint, des slots et des sauvegardes nommées sont livrés et testés headless ; la validation humaine du parcours joueur reste ouverte.
2. **Ne pas étendre le branchement générique des activités sans validation distincte** : l'exécuteur opt-in et le lien `link_harvest` sont livrés et testés ; les workflows F5, F6, F7 et de slots sont déjà livrés.
3. **Conserver le streaming en opt-in `--dynamic-world`** et mesurer transitions, mémoire et temps de chargement avant toute activation par défaut ; le gel arbitré des zones lointaines reste inchangé.
4. **Valider Windows sur la configuration réelle et faire rejouer la CI distante sur un état explicitement arrêté** ; ces résultats ne doivent pas être déduits des gates Linux locales.

Les systèmes de contenu avancés et les nouveaux univers restent hors de ce chantier tant que les fondations ci-dessus ne sont pas arbitrées et terminées.
