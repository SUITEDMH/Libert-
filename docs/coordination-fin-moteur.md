# Coordination pour finir le moteur

- **Version :** 1.0
- **Révisions récentes :** validation applicative des snapshots avant `RecoverAsync`, refus des classes SQLite invalides de `SlotId`, sauvegarde v5 et historique nommé Godot, revue bugs hunter et checklist Agent B.
- **Statut :** Brouillon, conduite seule confiée par le porteur le 2026-12-30
- **Date :** 2026-12-30
- **Conduite actuelle :** le porteur est seul responsable du moteur. Les branches Agent B sont des sources de comparaison ; leur travail doit être inventorié avant réutilisation, sans fusion automatique ni duplication.
- **Dépendances :** `docs/etat-du-moteur.md`, `docs/ROADMAP.md`, `docs/matrice-ecart-canonique.md`, ARCH-004, ARCH-007, ARCH-009 et ADR-0009
- **Document parent :** `docs/etat-du-moteur.md`
- **Périmètre :** organisation des travaux restants. Ce document ne vaut ni validation fonctionnelle, ni validation Windows, ni autorisation de workflow GitHub.

## 1. Objectif et point de départ

L'objectif est de **finir le moteur avec l'ensemble des chantiers encore ouverts**, en travaillant en parallèle sans refaire les mêmes tâches. Les fondations et le câblage hôte sont traités d'abord ; les extensions de gameplay et de contenus sont planifiées ensuite, avec leurs validations propres.

Branche de travail : `feature/moteur-familles-jouables`. La répartition initiale part de `8437319` ; chaque nouveau lot part du HEAD poussé le plus récent.

Le socle déjà livré ne doit pas être refait : SQLite v5, migration vers `default`, noms facultatifs et renommage exact, rétention par slot, reprise isolée par `SnapshotId + SlotId`, comparaison des métadonnées de reprise, durcissement de la capture et des types SQLite, sauvegarde physique `BackupAsync`, contrôle d’intégrité SQLite, capture active par projection et validation adverse des captures sélectionnées, ainsi que le socle de streaming dynamique. La référence locale au 2026-12-30 après les lots checkpoint, slots, sauvegardes nommées Godot, le correctif du loader régional, le correctif d’index de tick, le correctif de chronologie des captures et le correctif des captures décodées malformées est de **1 483 tests en Debug et en Release**, builds Godot **0 avertissement/0 erreur**, campagne **13/13** et reprise dynamique **2 vérifications**. Ces mesures courantes doivent être rejouées après chaque changement de code ; elles ne valent pas validation Windows ou CI distante. Les totaux des incréments antérieurs restent des mesures historiques.

## 2. Responsabilités

| Acteur | Périmètre attribué | Responsabilité principale |
|---|---|---|
| **Agent A — moteur et intégration** | Fondations C#, persistance, capture/restauration, streaming et fichiers transverses | Corriger les défauts démontrés, terminer les chantiers moteur, intégrer les branches et produire les gates de validation. |
| **Agent B, extensions Godot/hôte (sources historiques)** | Branches Godot/hôte puis extensions | Fournir des travaux de comparaison ; la conduite actuelle est seule, toute réutilisation après inventaire du HEAD courant. |
| **Porteur** | Tests Windows, validations humaines et arbitrages | Exécuter `docs/verification-windows.md` sur une configuration Windows réelle, valider les workflows et autoriser séparément toute CI distante. |

Les tests Windows ne sont attribués à aucun agent. L'agent B ne doit pas les présenter comme faites et ne doit pas modifier la checklist pour simuler une validation.

## 3. Frontières de fichiers pour le lot immédiat

| Propriétaire | Fichiers réservés |
|---|---|
| **Agent A** | `src/Libert.Core/**`, `src/Libert.Persistence/**`, `src/Libert.Simulation/**` hors fichiers de sauvegarde partagés ci-dessous, `src/Libert.Composition/**`, les fichiers de streaming de `Libert.World` et les tests correspondants. |
| **Agent B** | `godot/**`, `tools/HookCampaign/**`, ainsi que `src/Libert.Simulation/Sessions/SessionCoordinator.Saves.cs` et `SessionSaveOptions.cs` uniquement pour le câblage du checkpoint. |
| **Agent A / intégration seule** | `SessionCodecs.cs`, `SessionCapturePayload.cs`, les documents partagés (`etat-du-moteur.md`, `ROADMAP.md`, `matrice-ecart-canonique.md`, ARCH et ADR) et toute fusion. L'agent B signale les changements transverses nécessaires au lieu de les modifier en parallèle. |

Si un fichier partagé devient indispensable au lot de l'agent B, celui-ci s'arrête et demande une attribution avant de l'éditer. Cela évite deux modifications concurrentes du même contrat.

## 4. Travail immédiat, en parallèle

### 4.1 Agent A — fondations du moteur

1. **Terminer l'audit capture/entités/streaming** en lecture seule d'abord. Ne corriger qu'un défaut reproductible et consigner la preuve ; aucun défaut canonical GUID n'est réputé confirmé à ce stade.
2. **Traiter les chantiers de persistance encore ouverts** : récupération automatique après corruption et validation des contrats restants d'ARCH-004. La restauration explicite depuis un backup sain est livrée par `RecoverAsync` avec quarantaine et tests adversariaux ; la configuration de version de production est livrée côté composition au commit `003fbfa`. Le câblage Godot est désormais conduit par le porteur seul (§4.2). La copie physique `BackupAsync` et le contrôle `PRAGMA integrity_check` à l'initialisation sont déjà livrés et ne doivent pas être refaits.
3. **Avancer le socle de streaming sans changer son opt-in** : `CaptureRegionState` fournit un fragment par région depuis l'archive en mémoire et `ReadCapturedState(state, entityIds)` ainsi que la restauration régionale JSON offrent une lecture selective sans décodage des valeurs hors sélection. Le filtrage des systèmes sur les zones actives est livré par la projection active, sans prédicat spatial redondant ni désactivation de systèmes entiers. Les budgets atomiques de transition et le LOD/culling de présentation sont implémentés avec mesures séparées ; l’API de projection en lecture seule des ResourceNode est livrée dans ARCH-010 ; restent la calibration des seuils sur machine cible. La politique de gel des zones éloignées est arbitrée le 2026-12-30 (gel conservé, sans rattrapage), et l'activation par défaut reste écartée.
4. **Traiter les fondations transverses restantes** : consolidation des contrats publics et dépendances (`SYS-CORE`), mondes en veille et longues durées (`SYS-CLOCK`), courses longues et dérives de stocks/familles.
5. Ajouter les tests ciblés, relire le diff, puis exécuter les gates complètes avant de pousser le lot validé.

### 4.2 Travaux Agent B et intégration courante

> **Relais Agent A → Agent B — 2026-12-30, commit `003fbfa`** : la configuration de production est désormais centralisée côté Agent A dans `SqliteSessionCaptureWriter.ProductionGameVersion`, dont la valeur validée est **`0.1.0`**. Le défaut prototype `SqliteSessionCaptureWriter.PrototypeGameVersion` reste **`unknown`**. Des tests ciblés couvrent l'écriture de `0.1.0` et le refus des versions `null`, vides ou composées d'espaces.
>
> **Câblage réalisé dans l'intégration courante** : `godot/Main.Saves.cs` utilise `SaveGameVersion = SqliteSessionCaptureWriter.ProductionGameVersion` pour les writers default et checkpoint, et route F5 nommé vers le writer default sans modifier F6. Les builds Godot Debug/Release et la campagne **13/13** sont verts ; ces mesures ne valent ni validation Windows ni CI distante.

#### Revue bugs hunter — résultat au 2026-12-30

- **Défauts reproduits et corrigés** : un backup au schéma v4 valide mais contenant `PayloadJson = "{ broken"` était accepté par `RecoverAsync`, alors que `LoadAsync` le refuse. Le parcours applicatif de chaque snapshot avec `ListAsync`/`LoadAsync` sur la copie temporaire corrige ce cas. Un second test a aussi prouvé qu'un `SlotId` stocké en BLOB pouvait être lu comme texte puis absent du filtre par slot, laissant la récupération accepter la ligne ; `typeof(SlotId)` est désormais vérifié avant la lecture. Les deux tests adversariaux refusent la base sans modifier l'original ni créer de quarantaine. Les API restent explicites et ne déclenchent aucune reprise automatique.
- **Capture/restauration — exception de `codec.Read`** : l'audit en lecture seule a reproduit qu'une `InvalidOperationException` levée par un codec s'échappait de `ReadCapturedState`. Le test adversarial `ACodecFailure_IsReturnedAsAResultInsteadOfEscaping` est passé du rouge au vert : `ReadCapturedStateCore` convertit désormais cette exception en `entity.restore_invalid_state`, avec l'exception conservée dans l'erreur, et `RestoreState` ne laisse aucune entité partielle. Tests adversariaux **10/10**, suites Debug et Release **1 477/1 477**, builds Godot **0/0**, campagne **13/13**.
- **Capture/restauration — exception de comparaison dans `RestoreSelected`** : l'audit des appels `codec.Write` a reproduit qu'une `FormatException` pouvait s'échapper de `ValidateExisting` lorsqu'une entité existante était comparée à une capture décodée. Le même test adversarial a été étendu, puis le correctif cible `ValidateExisting` : toute exception de comparaison retourne `entity.restore_invalid_state`, conserve le détail dans `Error.Details` et laisse l'entité existante inchangée. Preuve rouge `/tmp/libert-codec-write-existing-red.log`, vert `/tmp/libert-codec-write-existing-green.log`, `/tmp/libert-codec-all-targeted-green.log` et `/tmp/libert-codec-all-targeted-green-final.log` ; suites finales Debug et Release **1 477/1 477**, builds Godot **0/0**, campagne **13/13** (`/tmp/libert-codec-read-write-*`).
- **Loader régional — capture du store cible** : `MaterializeFresh` utilisait `CaptureState`, dont le contrat lève une exception pour un composant sans codec, malgré son API `Result`. Le test `MaterializeFresh_WithAnUnregisteredTargetComponent_ReturnsFailureWithoutMutation` a reproduit l'`InvalidOperationException` sans mutation. Les copies internes utilisent désormais `CaptureDecodedState` puis `EncodeSelectedState` ; le refus retourne `entity.capture_unknown_component` et laisse la cible intacte. Preuves `/tmp/libert-loader-unregistered-red.log` et `/tmp/libert-loader-unregistered-green.log`, cibles régionales **54/54**, suites finales Debug et Release **1 478/1 478**, builds Godot **0/0**, campagne **13/13** (`/tmp/libert-loader-final-*`, `/tmp/libert-loader-campaign.log`).
- **Horloge — index de tick maximal** : `SimulationLoop.Update` calculait le prochain index avec `checked` hors de la frontière `Result` ; un tick en attente à `long.MaxValue` levait donc `OverflowException`. Le test `Update_MaxTickIndexReturnsFailureWithoutExecutingTick` a reproduit ce cas puis vérifie le refus `simulation_loop.tick_index_overflow`, sans tick exécuté, sans avancer l’index et avec le temps en attente conservé. Preuves `/tmp/libert-loop-index-red.log` et `/tmp/libert-loop-index-green.log`, `SimulationLoopTests` **23/23**, suites finales Debug et Release **1 479/1 479**, builds Godot **0/0**, campagne **13/13** (`/tmp/libert-loop-final-*`, `/tmp/libert-loop-campaign.log`). Correctif validé par les gates locaux et publié dans `6cabc6a` sur la branche de travail convenue.
- **Capture/restauration — chronologie des captures** : l’audit a reproduit qu’une capture avec `instant + pending + fraction > long.MaxValue` était acceptée par le writer et le parseur, puis provoquait `session.initialization_exception` après initialisation au lieu du refus `session.invalid_capture` avant initialisation. La validation combinée est maintenant présente dans `SessionCoordinator.Opening`, `SqliteSessionCaptureWriter` et `SessionCapturePayload`, sans modifier le format du payload ni `SnapshotInfo`. Rouges : `/tmp/libert-restore-timeline-red-2.log`, `/tmp/libert-capture-writer-timeline-red.log`, `/tmp/libert-capture-parser-timeline-red.log` ; verts : `/tmp/libert-restore-timeline-green.log`, `/tmp/libert-capture-writer-timeline-green.log`, `/tmp/libert-capture-timeline-targeted-green.log`. Gates complets Debug/Release **1 482/1 482**, Godot **0/0**, campagne **13/13** (`/tmp/libert-timeline-final-*`, `/tmp/libert-timeline-campaign.log`).
- **Captures décodées malformées** : `EntityStoreSystem.RestoreSelected` laissait échapper une `NullReferenceException` pour une capture décodée dont la liste d’entités était nulle. Le test `AMalformedDecodedCapture_IsReturnedAsAResultInsteadOfEscaping` couvre aussi les entités, composants et codecs nuls ; la validation structurelle retourne désormais `entity.restore_invalid_state` sans mutation. Rouge `/tmp/libert-decoded-structure-red.log`, vert `/tmp/libert-decoded-structure-green.log`, rollback ciblé `/tmp/libert-decoded-structure-regression-green.log` ; gates complets Debug/Release **1 483/1 483**, Godot **0/0**, campagne **13/13** (`/tmp/libert-decoded-final-*`, `/tmp/libert-decoded-campaign.log`).
- **Agent A, métadonnées nommées** : `origin/agent-a/named-save-metadata` (`5b97d29`) a été testée dans un worktree detached : **8/8 `NamedSaveTests` verts**. Les contrats de `4f24663` ont été adaptés dans le commit de persistance `4313bab` ; le test de reprise après renommage a été réintégré séparément dans le lot historique.
- **Reprise nommée — défaut corrigé le 2026-12-30** : l'audit en lecture seule a reproduit que `SessionResume.HasSameResumeMetadata` ignorait `Name`. La comparaison inclut maintenant le nom et `ResumeMetadataComparison_RefusesEveryChangedField` couvre le changement entre la liste et la relecture ; le test ciblé est passé du rouge au vert, puis les suites Debug et Release sont revenues à **1 477/1 477**. **Arbitrage du porteur :** la limite ARCH-004 pour `GameVersion`, `UniverseContext` et `IntegrityStatus` est documentée et conservée, sans extension du contrat `SnapshotInfo`.
- **Agent B, workflows** : sur `origin/agent-b/named-save-history` (`e366cf6`), builds Godot Debug et Release **0 avertissement/0 erreur** et hooks `named-saves`, `slots`, `checkpoint` **3/3 verts** après import Godot et builds Debug/Release ; suite Release **1 406/1 406**. Ce résultat porte sur ce worktree, pas sur l'intégration. Ne pas fusionner en bloc : cette branche mélange Godot et des changements Agent A, et son total ne remplace pas les tests de récupération de l'intégration. L’UI a été adaptée sélectivement au HEAD courant, sans appliquer la branche entière.

#### Streaming et performance — incrément du 2026-12-30

- `DynamicRegionStreamer.CaptureRegionState(regionId)` produit le JSON de la fermeture d'une région depuis l'archive complète, même si elle est déchargée, sans modifier la projection active. Deux tests couvrent la région distante/restauration sélective et le refus d'une région absente sans mutation ; la suite `DynamicRegionStreamerTests` est **28/28**.
- Cette API ne change ni le format SQLite ni l'activation opt-in. Le filtrage des systèmes sur la projection active est désormais couvert par `DynamicRegionSystemFilteringTests`, sans prédicat spatial redondant. L’API de projection des ResourceNode est traitée dans ARCH-010 ; la calibration des seuils sur machine cible reste ouverte. La politique de gel des zones éloignées est arbitrée le 2026-12-30 : gel conservé, sans rattrapage.
- **Lecture JSON selective livrée** : `ReadCapturedState(state, entityIds)` valide la structure et toutes les clés de la capture, mais ne décode que les entités demandées avec tous leurs composants. La restauration régionale JSON fait une passe interne de fermeture puis une seconde passe complète pour les entités sources retenues, avant l'unique `RestoreSelected` atomique. Les clés inconnues sont refusées partout ; les valeurs hors sélection ne sont pas décodées dans ce chemin opt-in, tandis que la lecture complète reste stricte. Tests adversariaux **10/10**, restauration régionale **10/10**, suite **1 421/1 421** en Debug et Release, builds Godot **0/0**, campagne **10/10**. Un benchmark indicatif est ajouté à `CaptureBenchmarks`, sans valider de budget de transition.
- **Systèmes sur zones actives et fermeture familiale livrés** : la projection active reste l'unique source de sélection ; Needs/Health, Aging, Incident, Weather, Wander et Regrowth sont couverts, avec fail-open et conservation des entités globales/hors régions/fermetures. La restauration et la projection incluent maintenant l'héritier, les alliances et les conflits familiaux, y compris leurs liens entrants symétriques. Suite **1 434/1 434** en Debug et Release, builds Godot **0 avertissement/0 erreur**, campagne **10/10**, reprises dynamique et objet porté **2 vérifications chacune**.
- **Budgets de transition et LOD de présentation livrés** : reports atomiques
  optionnels, retry asynchrone sans doublon de worker, remplacement explicite du
  focus, carrés/points 2D et cubes/plans 3D, benchmarks .NET et Godot. Mesure
  historique de ce lot : suite **1 456/1 456** en Debug et Release, builds Godot
  **0/0**, campagne **10/10**, reprise dynamique **2 vérifications**. Les seuils
  hard restent à calibrer.
- **Projection des états des ResourceNode livrée — lot du 2026-12-30** :
  `GetResourceNodeProjectionState(s)` expose `Missing`, `Active`, `Archived`,
  `PendingLoad` et `PendingUnload` sans composant ni codec persisté. Les tests
  couvrent le worker bloqué, les préparations obsolètes, la récolte à zéro, la
  repousse active, l’archive figée et le focus explicite. Ciblés Release **4/4**,
  suite **1 460/1 460** en Debug et Release, builds Godot **0/0**, campagne
  **10/10**, reprise dynamique **2 vérifications**. Windows et CI distante non
  validés.

#### Checklist de câblage Godot, état au 2026-12-30

Les branches de l'agent B partent de HEAD plus anciens que `feature/moteur-familles-jouables`. Avant intégration, repartir du HEAD courant et résoudre les conflicts sans écraser le travail d'un autre agent. Ne pas empiler aveuglément `checkpoint-godot`, `slot-selection-godot` et `named-save-history` : cette dernière contient déjà des versions des workflows slots et checkpoint.

Revue des lots : `a971abc` a été adapté sélectivement pour les slots ; `5488f18` est déjà intégré pour le checkpoint. Les métadonnées de `4f24663` sont intégrées dans `4313bab`, et l’historique Godot de `e366cf6` a été adapté sélectivement au HEAD courant. Aucune branche Agent B entière n’a été appliquée, et les suppressions héritées des bases anciennes ne doivent pas être réintroduites.

- [x] **Version de production** : `godot/Main.Saves.cs` utilise `SqliteSessionCaptureWriter.ProductionGameVersion` (`0.1.0`) pour les writers default et checkpoint ; `unknown` reste le défaut prototype côté composition. Le hook vérifie les deux versions.
- [x] **Checkpoint** : le workflow de `agent-b/checkpoint-godot` (`5488f18`) est adapté à l'hôte courant avec `HostSessionCaptureWriter`, `Main.Checkpoint.cs` et le hook `checkpoint`. Les checkpoints sont distincts, le slot `default` n'est pas remplacé et la reprise par défaut reste inchangée ; campagne courante **13/13**, modes normal et dynamique verts.
- [x] **Sélection des slots** : le lot `agent-b/slot-selection-godot` (`a971abc`) est adapté au HEAD courant avec `godot/Main.Slots.cs`, `godot/Main.SlotsTest.cs`, `godot/SlotSelectionPanel.cs`, les adaptations de `Main.Bootstrap.cs`, `Main.Editor.cs`, `Main.Saves.cs` et le hook `slots`. Le choix exact, la déduplication, les identifiants invalides et l'absence de fallback sont prouvés par **20 vérifications** ; campagne courante **13/13**. La validation humaine Windows reste ouverte.
- [x] **Sauvegardes nommées et historique** : les contrats v5 de `4f24663` (`INamedSessionCaptureWriter`, `RenameAsync`) sont intégrés, puis le workflow Godot de `agent-b/named-save-history` a été adapté séparément : `godot/Main.NamedSaves.cs`, `godot/Main.NamedSavesTest.cs`, `godot/SaveHistoryPanel.cs`, `godot/SaveNamePanel.cs`, les adaptations d'hôte et le hook `named-saves`. F5, F7, les doublons de noms, les refus sans modification et le renommage exact `(SnapshotId, SlotId)` sont couverts par **21 vérifications** ; campagne **13/13**. La validation humaine Windows reste ouverte.
- [ ] **Récupération explicite depuis un backup** : `RecoverAsync` est une API Agent A, pas un appel automatique à ajouter au démarrage. Son validateur reconnaît maintenant le schéma v5 et `SaveName`, avec les tests de récupération verts. Si un câblage hôte est demandé, cadrer d'abord la source du backup, l'action utilisateur, la journalisation de la quarantaine et les tests ; ne pas masquer une corruption par une restauration silencieuse.
- [x] **Intégration Godot et preuves** : les adaptations checkpoint, slots et sauvegardes nommées de `Main.Bootstrap.cs`, `Main.Editor.cs`, `Main.Saves.cs`, `Main.Status.cs`, `Main.cs`, `HostSessionCaptureWriter.cs` et `tools/HookCampaign/HookSpec.cs` sont intégrées au HEAD courant, avec les fichiers de slots et d'historique. Tests Debug/Release **1 477/1 477**, builds Godot **0/0** et campagne **13/13** ; Windows et CI distante non validés.

1. **Workflow Godot du checkpoint, livré** : F6 écrit un snapshot `Checkpoint` distinct et non destructif dans le slot `checkpoint`, sans modifier SQLite, la reprise par slot ou sa comparaison des métadonnées.
2. **Câblage et preuve, livrés** : les writers default/checkpoint utilisent `ProductionGameVersion`, les hooks checkpoint, slots et sauvegardes nommées utilisent des bases isolées, les panneaux de reprise, F5 et F7 sont câblés, et la campagne compte **13/13 hooks**. La validation humaine du parcours reste ouverte.
3. **Encapsuler progressivement les écritures directes Godot/logique** dans des cas d'usage de l'hôte, en commençant par le checkpoint et les sauvegardes, sans déplacer les règles métier dans Godot.
4. **Conserver les preuves de non-régression** : pour chaque prochain lot, rejouer les tests ciblés, les builds Godot Debug/Release, la campagne et les reprises concernées.
5. **Ne pas exécuter les tests Windows et ne pas activer les workflows GitHub sans autorisation explicite.** Pousser les lots validés sur la branche de travail convenue, jamais directement sur `main`.

### 4.3 Porteur

- Exécuter la checklist `docs/verification-windows.md` : compilation, tests Debug/Release, lancement Godot, sauvegarde, reprise, refus `--new-game`/`--no-saves`, hooks et campagne.
- Valider ou arbitrer le parcours joueur de slots, F5/F7 et l’historique nommé, les contrats ADR-0009 et la politique de streaming ; les workflows Godot sont implémentés et prouvés headless, sans validation Windows.
- Autoriser séparément toute activation ou modification d'un workflow GitHub.

## 5. Registre de tout le travail restant

Les lignes ci-dessous restent ouvertes jusqu'à preuve et validation. Elles ne sont pas toutes à implémenter dans le socle actuel : les lots soumis à validation sont explicités.

| Chantier | Contenu restant | Responsable et condition |
|---|---|---|
| Fondations et persistance | Contrats transverses, récupération automatique après corruption SQLite (restauration explicite depuis un backup livrée), validation des contrats ARCH-004, limite documentée de `GameVersion`/`UniverseContext`/`IntegrityStatus`, capture par région et filtrage des systèmes par projection active livrés | **Agent A**, avec tests et revue d'intégration. La version de production est livrée côté composition ; la sauvegarde physique `BackupAsync` et le contrôle d’intégrité à l’initialisation sont déjà livrés. La comparaison de `Name` est livrée et testée ; l'arbitrage du 2026-12-30 conserve le contrat `SnapshotInfo` et documente ces trois champs restants. |
| Streaming et performance | Capture par région, lecture JSON selective, budgets atomiques, LOD/culling de présentation et projection en lecture seule des ResourceNode livrés avec mesures séparées ; une passe locale de trois benchmarks est consignée dans ARCH-007 §5, tandis que restent la calibration sur machine cible et les cartes/topologie complète ; la politique de gel des zones éloignées est arbitrée (gel conservé) | **Agent A** pour le code et les mesures ; **porteur** pour l'arbitrage de gameplay. `--dynamic-world` reste opt-in. |
| Checkpoint Godot et hôte | Workflow F6 distinct non destructif, writers default/checkpoint, `GameVersion` vers `ProductionGameVersion` et hook isolé sont livrés ; encapsulation Godot/logique et validation humaine du parcours restent à suivre | **Conduite seule**, avec tests et revue d'intégration. |
| Historique nommé | SQLite v5, writer nommé, F5/F7, renommage exact et tests headless sont livrés ; validation humaine du parcours et du format reste à faire | **Conduite seule** pour l’intégration ; **porteur** pour la validation Windows, sans modifier les contrats partagés sans autorisation. |
| Sélection UI des slots | Panneau et hook de reprise par slot sont livrés avec **20 vérifications** et campagne courante **13/13** ; validation humaine du parcours joueur et de Windows restant à faire | **Conduite seule**, avec tests et revue d'intégration. |
| Contenus et outillage (`SYS-DATA`, `SYS-TOOLS`) | Localisation, import/export, traçabilité individuelle des activités/métiers et sémantique d'exécution des contenus | **Agent B**, dans des lots validés séparément ; aucun nouveau contenu JSON dans le socle actuel. |
| Personnages et relations (`SYS-CHAR`, `SYS-LINEAGE`, `SYS-HEALTH`, `SYS-PERSONALITY`, `SYS-REL`) | Avatar modulaire, rigs, morphologie et parité 2D/3D ; génétique, grossesse, testament et succession ; maladies, handicaps et conséquences visuelles ; mémoire, préférences, confiance, réputation et historique relationnel | **Agent B**, un domaine à la fois après cadrage et tests d'acceptation. |
| PNJ, population et société (`SYS-NPC`, `SYS-POP`, `SYS-SOCIETY`) | Objectifs, habitudes, simulation détaillée/intermédiaire/agrégée ; migrations, mariages, épidémies et agrégation démographique ; institutions, droit, titres et politique | **Agent B**, après arbitrage des règles et des niveaux de simulation. |
| Économie et métiers (`SYS-ECON`, `SYS-JOBS`) | Demande, prix, monnaie, propriété, faillite, héritage ; carrières, formation, activités automatiques et résultats | **Agent B**, avec validation des règles et sans écrire de C# pour un métier lorsqu'un format de contenu validé sera prévu. |
| Activités, combat, transport et apprentissage (`SYS-ACT3D`, `SYS-COMBAT`, `SYS-TRANSPORT`, `SYS-LEARNING`) | Exécuteur générique, effets différés et activités pilotées par les documents ; combat direct/automatique, guerre et mobilisation ; montures, bateau, aviation, véhicules, services et itinéraires ; école, cours, examens et révision | **Agent B** seulement après validation distincte. ADR-0009 est `Accepté` pour les contrats minimaux ; aucun exécuteur générique, contenu JSON ou scène Godot dans ce socle sans validation distincte. |
| Univers, époques et magie (`SYS-MAGIC`, univers supplémentaires) | Univers et époques supplémentaires avancés ; extension fantastique optionnelle | **Agent B** après nouveau cadrage. Ne pas activer la magie par défaut dans l'univers réaliste actuel. |
| Art et assets (`SYS-ART`) | Pack Drive, rigs, modularité, éclairage, licences et budgets niveau A | **Porteur/responsable artistique** pour les assets et licences ; code de rendu éventuel attribué séparément. |
| Plateformes et exploitation (`SYS-OPS`, `SYS-QUALITY`) | Validation Windows, packaging, crash reports, benchmarks reproductibles et licences | **Porteur** pour Windows, licences et autorisations ; **agent B/intégration** pour le packaging et les crash reports après cadrage. |
| CI distante | Workflows GitHub et run distant vert | **Bloqué tant que le porteur n'a pas donné une nouvelle autorisation explicite.** Aucun agent ne les active ou ne les modifie. |

## 6. Règles de collaboration et de livraison

1. Partir du même HEAD poussé le plus récent, mais travailler sur des branches ou worktrees distincts. Ne pas utiliser `git checkout` ou `git reset` sur ce chantier.
2. L'agent B pousse sa branche dédiée après ses tests ; l'agent A relit le diff, intègre puis pousse uniquement les modifications validées sur la branche de travail convenue.
3. Ne pas éditer simultanément les fichiers transverses ou les documents partagés. L'intégration et la mise à jour de ces documents sont centralisées par l'agent A.
4. Pour chaque incrément : tests ciblés, `dotnet test Libert.sln` en Debug et Release, builds Godot Debug/Release, campagne et nouveaux hooks. Ne pas revendiquer une validation Windows ou une CI distante sans preuve correspondante.
5. Ne pas fusionner vers `main`, ne pas s'auto-valider et ne pas contourner un refus de restauration ou de sauvegarde.
6. Les statuts `Proposé`, `À confirmer` et `Ouverte` restent ouverts tant que le porteur ne les a pas arbitrés. ADR-0009 est `Accepté` pour les contrats minimaux ; les APIs legacy de sauvegarde restent sur `default`.

## 7. Critère de fin

Le moteur est considéré comme terminé seulement lorsque tous les lots du registre ont soit une implémentation testée et validée, soit une décision explicite de report avec son arbitrage. La validation technique locale ne remplace pas la validation humaine Windows, les validations fonctionnelles ni l'autorisation éventuelle de la CI.
