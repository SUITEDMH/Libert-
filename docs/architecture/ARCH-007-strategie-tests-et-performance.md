# ARCH-007 — Stratégie de tests et critères de performance

**Version :** 1.2
**Statut :** Proposé
**Dépendances :** ARCH-001, ARCH-003, ARCH-005
**Document parent :** ARCH-001 — Architecture générale
**Décisions techniques applicables :** ADR-0007

> Stratégie de vérification du moteur et seuils de performance, consignés à la demande du porteur du projet le 2026-12-23. Les mesures de référence de ce document ont été prises dans le bac de développement Linux (SDK .NET 10.0.405, configuration Release) ; elles servent de point de comparaison, à remesurer sur la machine cible.

## 1. Objectifs

- Dire ce qui est testé, à quel niveau, et comment un changement prouve qu'il est sûr.
- Donner des seuils de performance mesurables, pas des impressions.
- Séparer clairement ce qui **gate** une livraison (la suite de tests) de ce qui **mesure** (les benchmarks), pour que la suite reste déterministe sur toutes les machines (ADR-0007).

## 2. Stratégie de tests

### 2.1 Niveaux

| Niveau | Où | Ce qu'il couvre | Exemples |
|---|---|---|---|
| Unitaire | `tests/Libert.*.Tests` | Règles métier pures : refus, bornes, ordres, égalités | `Zones.At`, `Skills.Set`, codecs |
| Composant | même suite | Services + `EntityStore` ensemble, sans session | `Lineage.AddParent`, `Personalities` |
| Session (E2E) | suites AI, Characters, Composition | Capture → sauvegarde → restauration → reprise, sur sessions réelles | `SessionNeedsTests`, `FamilyRestoreTests`, `PersonalityHistoryRestoreTests` |
| Persistance | `Libert.Persistence.Tests`, `Libert.Composition.Tests` | SQLite, migrations, rétention, refus de payloads | `SqliteSessionSnapshotStore` |

Le projet `benchmarks/Libert.Benchmarks` n'est **pas** une suite de tests : il mesure et imprime (§4).

### 2.2 Règles de déterminisme (obligatoires)

1. **Pas d'horloge murale** dans les assertions : sources de temps figées (`FrozenTimeSource`, `FakeMonotonicTimeSource`) ou graines fixées.
2. **Pas d'aléatoire non semé** : les scénarios passent par `SimulationRandomness` avec une graine connue.
3. **Pas d'attente, pas de sommeil, pas de réseau.**
4. **Pas d'assertion de durée** dans la suite de tests : un test qui échoue « parce que c'est lent » est un test à supprimer ou à déplacer vers les benchmarks (ADR-0007).
5. Chaque fonctionnalité (SES) livre **code + tests verts en Release et Debug** avant fusion ; la gate complète est `dotnet test Libert.sln -c Release` puis `-c Debug`.

La preuve Godot `--soak-test` complète ces tests avec la composition réelle de l'hôte :
deux sessions partent d'une même capture, l'état complet du store est comparé à chaque
tick pendant 1 000 ticks, et quatre sauvegardes/restaurations sont faites avec un writer
en mémoire. Elle ne remplace ni les tests unitaires ni les gates Release/Debug.

### 2.2 bis Campagnes adverses et garanties qu'elles tiennent

Une campagne adverse ne rajoute pas des exemples aux tests existants : elle attaque une
hypothèse précise avec un autre raisonnement (balayage systématique, charge générée,
payload fabriqué à la main) et laisse une trace de ce qu'elle a prouvé. Ce qui suit est
tenu par des tests nommés, pas par une intention.

| Zone | Garantie tenue | Tests |
|---|---|---|
| Sauvegarde et restauration | Un refus ne laisse jamais de store à moitié rempli : la passe de lecture refuse tout ce que l'application refuserait, y compris un identifiant d'entité vide. | `SaveRestoreAdversarialTests.APayloadFailingOnlyWhenApplied_LeavesNoHalfRestoredStore`, `ABadEntityAnywhereInThePayload_LeavesTheStoreEmpty` |
| Sauvegarde et restauration | Les champs d'enveloppe JSON inconnus sont refusés à la racine, sur une entité et sur un composant, sans écrire d'entité partielle. | `EntityStoreSystemTests.RestoreState_WithAnUnknownEnvelopeField_IsRefusedWithoutWriting` |
| Sauvegarde et restauration | Une capture tronquée n'échappe jamais par exception, et un refus laisse le store vide ; le balayage est déterministe, donc rejouable. | `ATruncationSweep_NeverEscapesAnExceptionAndNeverLeavesHalfAStore` |
| Sauvegarde et restauration | Une restauration est un remplacement, jamais une fusion, et jamais deux fois de suite. Une capture relue est la même capture, octet pour octet. | `AValidPayloadIntoANonEmptyStore_IsRefusedAndChangesNothing`, `RestoringTheSameCaptureTwice_KeepsTheFirstOne`, `ACaptureSurvivesARoundTripUnchanged` |
| Sauvegarde et restauration | Un composant sans codec fait refuser l'encodage au lieu de disparaître de la sauvegarde. | `AComponentWithNoCodec_StopsTheCapture` |
| Fondations transverses | Une session en pause ne fait pas avancer une autre session ; 10 000 ticks conservent horloge et index exacts ; Core/Simulation ne référencent pas Godot ni la persistance. | `SessionCoordinatorLoopTests.Update_PausedSessionDoesNotAdvanceAnotherSession`, `SimulationLoopTests.Update_LongRunKeepsExactClockAndTickIndex`, `SimulationClockTests.CoreAndSimulation_DoNotReferencePersistenceOrGodot` |
| Économie et familles | 10 000 échanges alternés conservent les unités ; 10 000 join/leave ne dérivent pas l’appartenance ; un refus anticipé d’échange ne mute ni les lignes ni `StateVersion`. | `TradesTests.Give_LongAlternatingRunConservesUnitsAndStockShape`, `FamilyTests.JoinLeave_LongRunKeepsMembershipFreeOfDrift`, `TradesTests.Give_WhenDestinationOverflows_LeavesBothStocksExactlyUntouched`, `TradesTests.Give_WithDuplicateSourceLines_RefusesWithoutMutation`, `TradesTests.Give_WithDuplicateDestinationLines_RefusesWithoutMutation` |
| Persistance SQLite | Les classes de stockage attendues sont contrôlées par `typeof(...)` ; huit types altérés sont refusés dans une `Result`, sans conversion implicite du provider. `UniverseContext NULL` et les migrations legacy restent valides. | `SqliteSessionSnapshotStoreTests.Load_WithWrongSqliteType_ReturnsAFailureInsteadOfThrowing` |
| Persistance SQLite | Toutes les surcharges de liste refusent un `SessionId` vide avec `persistence.invalid_session_id`, tandis que `null` continue de lister toutes les sessions. | `SqliteSessionSnapshotStoreTests.List_RejectsAnEmptySessionId` |
| Persistance SQLite | `BackupAsync` crée une copie indépendante réouvrable, ne remplace ni une destination existante ni la source et retourne un `Result` pour un parent invalide. | `SqliteSessionSnapshotStoreTests.BackupAsync_*` |
| Capture/restauration | `EncodeSelectedState` encode un sous-ensemble validé ; `CaptureActiveState` produit le fragment de projection du focus sans modifier le store actif. La capture complète de l’archive reste inchangée. | `EntityStoreSystemTests.EncodeSelectedState_FiltersEntitiesAndRefusesMissingSelection`, `DynamicRegionStreamerTests.CaptureActiveState_WritesOnlyTheProjectionAndKeepsTheCompleteArchive` |
| Capture/restauration | Les captures décodées avec composants dupliqués, métadonnées impossibles ou valeurs invalides sont refusées ; une exception de codec à l’encodage, au décodage ou à la comparaison d’une entité existante est convertie en `Result`, sans écriture partielle. | `EntityCaptureSelectionAdversarialTests.ACodecFailure_IsReturnedAsAResultInsteadOfEscaping` (10 cas) |
| Capture/restauration | La lecture JSON selective valide la structure et toutes les clés partout, mais n’appelle les codecs que pour les entités demandées ; une clé inconnue reste refusée et un refus ne mute pas le store. | `EntityCaptureSelectionAdversarialTests.ASelectiveRead_*`, `WorldRegionRestoreTests.RestoreRegion_FromJson_*` |
| Persistance SQLite | L’initialisation vérifie l’intégrité des pages SQLite et refuse une base corrompue même si son schéma reste lisible. | `CrashResumeAdversarialTests.Initialize_RefusesCorruptedDataPagesInsteadOfAcceptingThem` |
| Reprise par slot | Le snapshot est relu avec `SnapshotId + SlotId` dans la même requête ; un identifiant connu dans un autre slot ne peut pas être repris. Les métadonnées de la liste et de la ligne relue sont comparées. | `SqliteSessionLoaderTests.LoadSnapshot_InAnotherSlot_IsRefused`, `SessionResumeAdversarialTests.ResumeMetadataComparison_RefusesEveryChangedField` |
| Arrêt brutal et reprise | Une écriture interrompue avant son commit reste invisible pour les lecteurs, et son annulation ne laisse rien. Une base coupée en deux, supprimée ou remplacée par un dossier sous le store répond par un refus clair, jamais par une exception lâchée à l'appelant. | `CrashResumeAdversarialTests.AWriteInterruptedBeforeItsCommit_IsInvisibleAndLeavesNothing`, `ADatabaseCutInHalf_AnswersHonestlyInsteadOfThrowing`, `ADatabaseDeletedUnderTheStore_AnswersInsteadOfThrowing`, `AFolderWhereTheDatabaseShouldBe_IsRefused` |
| Arrêt brutal et reprise | La rétention automatique départage des sauvegardes d'horodatage identique par l'ordre d'écriture, garde les plus récentes, et ne touche jamais une sauvegarde manuelle. Un refus de lecture ne laisse pas le store coincé. | `AutomaticSavesAtTheSameInstant_KeepTheTwoLastWritten`, `AutomaticRetention_NeverPrunesAManualSave`, `ARefusedLoad_DoesNotLeaveTheStoreStuck` |
| Arrêt brutal et reprise | Un payload nul ne peut pas exister dans le fichier : la colonne est `NOT NULL`, donc c'est la base qui refuse, et la sauvegarde reste intacte. Un payload qui n'est pas un objet est soit refusé, soit transporté fidèlement, le refus appartenant alors à la restauration. | `ANullPayload_CannotEvenReachTheFile`, `APayloadThatIsNotAnObject_IsEitherRefusedOrCarriedFaithfully` |
| Rétention et sauvegardes décisives | Une sauvegarde décisive survit à toute rétention, n'en déclenche pas elle-même, et ne se compte pas avec les automatiques même à horodatage identique. La règle s'applique par session, jamais d'une session à l'autre, et vaut pour le fichier : deux instances du store partagent la même rétention. | `RetentionAdversarialTests.ADecisiveSave_OutlivesEveryAutomaticOne`, `ADecisiveSave_DoesNotPruneTheAutomatics`, `Retention_CountsPerSessionEvenWhenWritesInterleave`, `OneSessionsPruning_NeverTouchesAnother`, `TwoStoresOnOneFile_ShareTheSameRetention`, `ADecisiveAndAnAutomaticAtTheSameInstant_BothSurvive` |
| Rétention et sauvegardes décisives | L'ordre d'écriture décide, jamais l'horloge : une sauvegarde écrite en dernier avec un horodatage plus ancien est celle que la reprise prend et celle que la rétention garde. Une sauvegarde refusée ne déplace aucune sauvegarde gardée, et abaisser la rétention n'élague pas à l'ouverture, seulement à la prochaine écriture. | `TheClockGoingBackwards_KeepsTheLastWrittenSave`, `ARefusedSave_DoesNotDisturbTheKeptSaves`, `ALowerRetention_AppliesOnTheNextWriteNotAtOpen`, `TwoHundredAutomatics_LeaveExactlyTheLastOne` |
| Contenu (éditeur) | Un libellé n'est jamais vide ni fait de symboles ; un identifiant proposé passe toujours `ContentId.TryParse` et garde trois segments ; un brouillon appliqué deux fois écrit une fois ; un changement sur un élément supprimé avant l'enregistrement est refusé sans toucher au fichier. | `ContentEditorAdversarialTests` |
| Requêtes de zones | Le BVH conserve les limites incluses, la priorité de profondeur, l'ordre de création et le repli sur hiérarchie trafiquée ; les mutations de zones et les changements d'ordre invalident le snapshot. | `ZoneIndexTests.DeepestAt_MatchesLinearReference_OnEveryCell`, `At_InvalidatesWhenZonesAreCreatedAndRemoved`, `At_InvalidatesWhenCreationOrderChanges`, `At_FallsBackWhenAnUnrelatedHierarchyIsBroken`, `SpatialTree_HandlesExtremeCoordinatesWithoutOverflow` |

Défaut trouvé par la première de ces campagnes, et corrigé : `RestoreState` validait les
identifiants avec `Guid.TryParse` sans refuser l'identifiant vide. Un payload dont la
deuxième entité portait l'identifiant vide passait donc la lecture, ajoutait la première
entité, puis échouait à l'application : la restauration refusée laissait une entité
derrière elle.

### 2.3 Commandes

```text
dotnet test Libert.sln -c Release
dotnet test Libert.sln -c Debug
dotnet run --project benchmarks/Libert.Benchmarks -c Release
```

## 3. Critères de performance

### 3.1 Budgets

| Budget | Seuil | Origine |
|---|---|---|
| Une mise à jour hôte (`Update`) | **4 ms** de travail max (`SimulationLoopOptions.MaxUpdateDuration` par défaut) | Dans le code depuis l'orchestration des sessions (ARCH-005) |
| Transition dynamique atomique | Budget optionnel en entités ou durée estimée ; report avant mutation, sans perte silencieuse | ADR-0010 ; calibration initiale §5.2 |
| Surcoût de l'ordonnanceur par tick | ≈ 7 µs mesurés à 10–50 systèmes — **< 0,2 %** du budget de mise à jour | Mesure §5 |
| Un tick avec 1 000 PNJ errants (`ai.wander`) | **0,72 ms**, soit ~18 % du budget de mise à jour | Mesure §5 (SES-024), reconfirmée après l'index de zones |
| Tick qui dépasse le budget | Priorité donnée aux systèmes ; le temps restant reste en attente, aucun tick n'est sauté | Comportement existant |

### 3.2 Populations cibles (preiers jalons)

| Indicateur | Cible | Seuil d'alerte | Avant d'atteindre |
|---|---|---|---|
| Entités vivantes par session | ≤ 1 000 (copie sous le lock ≈ 0,5 ms) | ~1 500 (copie ≈ 1,6 ms, très sous une image) | 10 000 (copie ≈ 11 ms sous le lock, encodage ≈ 50 ms en tâche de fond, §5) |
| Zones dans `Zones.At` | ≤ 1 000 (requête indexée, §5.1) | ~5 000 (remesurer) | reconstruction après mutation et cartes très larges |
| Éléments d'un historique / d'un ensemble de traits ou de compétences | centaines, composant lu d'un bloc | — | pagination du composant si un personnage dépasse ~1 000 entrées |

Ces seuils décrivent les **premiers jalons** (villages, lignées, cartes locales). Les grandes populations relèvent de la Phase 5 (optimisations).

### 3.3 Dette de performance connue (mesurée, pas subie)

- **`EntityStore.Remove` et `With<T>` sont O(n)** sur l'ordre de création (dette notée en revue, assumée dans le code : « O(n): fine while populations stay modest »). Mesure §5 : le cycle create+add+remove passe de ~4 µs à ~31 µs par entité entre 100 et 10 000 entités — **sans effet à la cible ≤ 1 000**. Point de réévaluation : si ce cycle dépasse 50 µs/entité à la population cible, ou si un profilage le montre chaud, indexer l'ordre de création.
- **Capture en deux temps depuis SES-022** : sous le lock de session, seule la copie brute tourne (0,5 ms à 1 000 entités, 10,8 ms à 10 000, §5) ; l'encodage JSON part en tâche de fond dans la file de sauvegarde. Avant SES-022, l'encodage entier tenait le lock (114 ms à 10 000). Reste en Phase 5 si les populations dépassent ces seuils : réduire encore la copie.
- **Chargement à la demande (principe du porteur, Phase 5) : ne charger et ne simuler que ce qui est visible autour du joueur.** `DynamicRegionStreamer` et son planner chargent/déchargent les régions autour du focus, conservent l'archive complète et sont testés, y compris avec `--dynamic-world` dans Godot. La reprise complète sans ce mode charge encore tout le store. L’activation par défaut est écartée : le mode s’active manuellement avec `--dynamic-world`. `CaptureRegionState` fournit un fragment par région depuis l’archive en mémoire ; `ReadCapturedState(state, entityIds)` et la restauration régionale JSON offrent désormais une lecture sélective du JSON existant, sans décoder les valeurs hors sélection. Les systèmes consomment le store actif filtré par cette projection : aucun prédicat spatial redondant n’est ajouté, et leurs lectures secondaires suivent la même sélection. Les entités globales, le focus, les entités hors régions et les fermetures de références sont conservés ; sans focus lisible ou sans régions, la projection reste fail-open. Les budgets atomiques et le LOD/culling de présentation sont implémentés avec mesures séparées ; leurs seuils restent à calibrer. L’API de projection en lecture seule des ResourceNode est livrée dans ARCH-010 ; le chargement asynchrone des scènes Godot n’est pas décidé. La politique de gel des zones éloignées est arbitrée le 2026-12-30 : gel conservé, sans rattrapage ; la calibration des seuils sur machine cible reste ouverte.
- **`Zones.At` était un balayage linéaire** : référence de 170,7 µs à 1 000 zones dans le benchmark du 2026-12-23. **Corrigé par un index spatial BVH** : le snapshot est réutilisé tant que les composants `Zone` et l'ordre relatif des zones n'ont pas changé ; une hiérarchie trafiquée retombe sur l'ancien parcours point par point pour conserver ses erreurs. Mesure avant/après : §5.1.
- **Le déplacement payait ce balayage à chaque pas, et la mesure ne le voyait pas (corrigé).** `ai.wander` appelait `Zones.IsBlocked` pour chaque marcheur et chaque pas, donc un `Zones.At` complet, qui alloue l'ensemble des ancêtres de chaque zone candidate. Le tick à 1 000 PNJ coûtait **10,7 ms**, soit 2,7 fois le budget de mise à jour, alors que la ligne du tableau 3.1 annonçait encore 0,7 ms hérités d'une mesure antérieure à la collision. `ZoneIndex` lit la hiérarchie une fois par tick, ou réutilise le snapshot si aucun `Zone` ni l'ordre de création n'a changé (profondeur et drapeau précalculés), et répond sans allocation de balayage : **0,72 ms** à 1 000 PNJ, 4,9 ms à 10 000, soit un facteur 15 (0,68 ms avant la correction de débordement de `Interest` arrivée par `main`, qui passe les distances en décimal : 6 % de coût pour un filtre qui ne peut plus déborder). Le chemin d'origine est conservé en repli quand la hiérarchie est refusée (sauvegarde trafiquée), pour que le comportement ne change pas.
- **Le foyer d'intérêt était relu pour chaque entité (corrigé).** `Interest.IsNear` lisait la `Location` du joueur à chaque appel, soit un composant de plus par PNJ et par système. `Interest.FocusPoint` le lit une fois et `Interest.IsNear(point, point, rayon)` applique la même règle : mesure §5, le filtre de vue passe de 195 à 67 µs par image à 1 000 PNJ.
- **Le rendu de la salle payait `Zones.At` par PNJ et par image (corrigé).** Hôte : `UpdateRoomNpcs` appelait `Zones.At` pour chaque PNJ de chaque image, soit 10,4 ms par image à 1 000 PNJ. Les bornes du camp, gardées à la création, donnent la même réponse en temps constant : 0,06 ms. Le panneau de statut est reconstruit toutes les 200 ms au lieu de chaque image, et la pierre portée n'est réécrite que quand elle bouge.

## 4. Outils de mesure

`benchmarks/Libert.Benchmarks` — console sans dépendance externe, médianes sur itérations (chauffage inclus), quatre familles :

1. **EntityStore** : `Get`, `Set`, `Contains`, `With` complets, cycle create+add+remove, à N ∈ {100, 1 000, 10 000} ;
2. **Capture/restauration** : `EntityStoreSystem` avec taille du payload ; depuis SES-022 la famille sépare la copie brute `CaptureRawState` (ce qui tourne sous le lock) de l'encodage `EncodeState` (ce qui tourne hors lock), puis mesure `ReadCapturedState` complet contre une lecture d'un petit sous-ensemble ;
3. **Ordonnanceur** : un tick complet à 10 et 50 systèmes ;
4. **Zones** : `Zones.At` et `Zones.Create` (contrôle de chevauchement) sur une grille de 100 et 1 000 zones ;
5. **Transitions** : bascules atomiques entre régions et sélection pure de culling/LOD ;
6. **Godot** : hook opt-in `--view-benchmark` pour les frames 2D/3D avec et sans LOD, distinct des tests.

Ajouter un scénario = un bloc dans `Program.cs`, mêmes règles : chauffage, médiane, aucune assertion. **Les chiffres du §5 sont un instantané** : les remettre à jour à chaque changement des code mesuré, en gardant la date et la machine.

## 5. Mesures de référence (2026-12-23, bac Linux, Release)

### EntityStore — par opération (µs)

| Opération | N=100 | N=1 000 | N=10 000 |
|---|---|---|---|
| `Get<T>` | 0,13 | 0,14 | 0,13 |
| `Set` | 0,15 | 0,15 | 0,21 |
| `Contains` | 0,10 | 0,11 | 0,02 |
| `With<T>` complet (par entité) | 0,20 | 0,15 | 0,24 |
| Cycle create+add+remove (par entité) | 4,4 | 21,9 | 30,6 |

### Capture et restauration du store

| | N=100 | N=1 000 | N=10 000 |
|---|---|---|---|
| `CaptureRawState` (sous le lock, SES-022) | 0,05 ms | 0,5 ms | 10,8 ms |
| `EncodeState` (hors lock, tâche de fond) | 0,4 ms | 5,2 ms | 49,8 ms |
| `CaptureState` (total, référence) | 0,48 ms | 9,8 ms | 76,4 ms |
| Taille du payload | 15 ko | 151 ko | 1,52 Mo |
| `RestoreState` | 1,1 ms | 15,5 ms | 68,5 ms |

### Lecture JSON selective — instantané du 2026-12-30

Mesure Linux Release avec 25 itérations et 5 warmups, sélection de 1 % des entités
(au minimum une) :

| Entités | Sélection | Lecture complète | Lecture selective |
|---|---:|---:|---:|
| 100 | 1 | 1 889,20 µs | 1 528,30 µs |
| 1 000 | 10 | 16 774,70 µs | 10 022,90 µs |
| 10 000 | 100 | 62 107,60 µs | 35 251,70 µs |

Ces médianes sont un instantané indicatif, pas un seuil de performance. Elles ne valident
ni le budget hôte de 4 ms ni une transition asynchrone ; les mesures précédentes ont aussi
montré une variabilité importante.

### Vue du hôte : par image, côté moteur (N PNJ)

| Travail | N=100 | N=1 000 | N=10 000 |
|---|---|---|---|
| Filtre de vue, foyer relu par PNJ (avant) | 17 µs | 195 µs | 541 µs |
| Filtre de vue, foyer lu une fois (après) | 6,7 µs | 67 µs | 279 µs |
| Salle 3D, `Zones.At` par PNJ (avant) | 123 µs | 10 373 µs | 1 885 696 µs |
| Salle 3D, bornes du camp (après) | 6,0 µs | 60 µs | 184 µs |
| Panneau de statut complet | - | 9,2 µs par construction | - |

### Transitions et LOD — instantané du 2026-12-30

La calibration initiale est consignée dans [ADR-0010](../decisions/ADR-0010-transition-budgets-et-lod.md).
Sur le bac Linux Release du 2026-12-30, une bascule atomique entre deux régions
de `N` entités chacune mesure **0,962 ms** à `N=100`, **10,797 ms** à `N=1 000`
et **60,063 ms** à `N=10 000`. La sélection pure de culling/LOD, foyer lu une
fois, mesure 16,10 µs, 166,30 µs et 1 034,40 µs pour ces trois populations.

Le hook Godot `--view-benchmark` mesure séparément les frames 2D/3D avec et sans
LOD. La passe Xvfb/llvmpipe du même jour ne démontre pas de gain sur son petit
scénario ; elle sert seulement de point de comparaison. Ces instantanés ne sont
ni des assertions de tests ni des seuils universels. Les budgets hard restent
opt-in et sont à calibrer sur la machine cible avant activation.

### Projection des ResourceNode — instantanés du 2026-12-30

`ResourceProjectionBenchmarks` mesure la lecture après la projection initiale,
avec le setup et le warmup hors région chronométrée. Les valeurs ci-dessous sont
les fourchettes de deux passes Linux Release : 5 itérations et 2 warmups pour
`N=100` et `N=1 000`, 7 itérations et 2 warmups pour `N=10 000`. Chaque API est
mesurée sur un monde neuf.

| Entités par région | État unique (µs/op) | Projection complète (µs/op) |
|---:|---:|---:|
| 100 | 0,50 | 87,10–97,10 |
| 1 000 | 0,40–0,60 | 1 086,80–1 153,00 |
| 10 000 | 0,40–0,50 | 10 440,80–10 922,10 |

La lecture unique utilise des accès directs aux deux stores en réutilisant le plan
mis en cache ; elle évite le balayage supplémentaire des composants. La projection complète reste
un parcours O(n) et est destinée au diagnostic, pas à un appel à chaque frame à
grande population. Ces fourchettes ne sont ni des assertions de tests ni des seuils
universels ; la variabilité entre passes doit être conservée dans toute calibration.

Le hook Godot headless du même lot donne, avec/sans LOD, **6,903/6,905 ms en 2D**
et **6,902/6,914 ms en 3D**. C'est un instantané headless Linux, pas une preuve de
gain GPU ni un seuil de rendu.

### Chargement initial et allocations — instantanés du 2026-12-30

`StreamingCalibrationBenchmarks` est appelé en fin de benchmark pour ne pas perturber
les autres séries. Les valeurs sont les fourchettes de deux passes Linux Release
isolées : 10 itérations et 2 warmups pour `N=100` et `N=1 000`, 5 itérations et
2 warmups pour `N=10 000`. La projection initiale part du store complet ; chaque
échantillon utilise un monde neuf. Les allocations de transition sont mesurées sur
un monde déjà projeté, après deux warmups. Le setup et les warmups ne sont pas
chronométrés.

| Entités par région | Projection initiale (µs/op) | Allocations initiales (Kio/op) | Allocations transition (Kio/op) |
|---:|---:|---:|---:|
| 100 | 476,10–498,60 | 273,89–273,98 | 476,03–476,12 |
| 1 000 | 2 599,70–2 677,40 | 2 934,15–2 934,24 | 4 548,49–4 548,59 |
| 10 000 | 84 809,00–84 877,10 | 25 847,33–25 847,40 | 41 653,76–41 657,41 |

Les allocations sont les octets managés alloués sur le thread appelant pendant
`Update`, convertis en Kio (1 024 octets), pas la mémoire résidente du processus.
Les temps peuvent varier entre passes, notamment à `N=10 000` ; les passes
précédentes ont montré une variabilité plus large. Ces instantanés ne sont ni des
assertions de tests ni des seuils de chargement ou de mémoire.

### Passe de calibration du 2026-12-30 — trois passes Linux Release

Après l'arbitrage de conservation du contrat de reprise, trois exécutions de
`dotnet run --project benchmarks/Libert.Benchmarks -c Release --no-restore` ont été
conservées. Les tableaux donnent les fourchettes de ces passes ; les scénarios
conservent leurs itérations et warmups définis dans le code.

| Mesure | N=100 | N=1 000 | N=10 000 |
|---|---:|---:|---:|
| Transition atomique (ms) | 0,988–1,240 | 11,083–11,877 | 58,876–69,810 |
| Projection initiale (ms) | 0,451–0,523 | 2,640–3,537 | 43,065–81,783 |
| Allocations initiales (Kio/op) | 273,89–273,98 | 2 934,15–2 934,24 | 25 847,30–25 847,41 |
| Allocations de transition (Kio/op) | 476,03–476,12 | 4 548,24–4 548,59 | 41 653,72–41 657,43 |

Les passes Godot séparées donnent, avec/sans LOD, **6,893/6,896 ms en 2D** et
**6,907/6,918 ms en 3D** en headless. La passe Xvfb/Mesa llvmpipe donne
**19,539/15,920 ms en 2D** et **9,203/9,619 ms en 3D**. Ces petits scénarios ne
démontrent aucun gain GPU et ne valident aucun seuil de rendu.

### Passe de calibration du 2026-12-30 après durcissement des captures

Trois exécutions de `dotnet run --project benchmarks/Libert.Benchmarks -c Release
--no-restore` ont été conservées dans `/tmp/libert-benchmarks-pass-1.log` à
`/tmp/libert-benchmarks-pass-3.log`. Les fourchettes ci-dessous sont un nouvel
instantané Linux Release, distinct des mesures historiques :

| Mesure | N=100 | N=1 000 | N=10 000 |
|---|---:|---:|---:|
| Transition atomique (ms) | 1,018–1,102 | 18,838–24,262 | 51,105–65,256 |
| Projection initiale (ms) | 0,484–0,509 | 2,504–2,653 | 39,718–50,015 |
| Allocations initiales (Kio/op) | 281,90–281,99 | 3 012,47–3 012,56 | 26 628,75–26 628,86 |
| Allocations de transition (Kio/op) | 492,05–492,14 | 4 705,13–4 705,23 | 43 216,55–43 217,72 |

Les trois passes Godot 4.8 Mono headless (`/tmp/libert-view-benchmark-pass-1.log`
à `-3.log`) donnent, avec/sans LOD, **6,896–6,907/6,901–6,908 ms en 2D** et
**6,894–6,903/6,897–6,916 ms en 3D**. Ces petites mesures ne valident ni un gain
GPU ni un seuil de rendu. Les seuils `MaxEntities`/`MaxDuration`, la politique de
gel et l’activation de `--dynamic-world` restent inchangés ; la calibration sur
machine cible reste ouverte.

### Passe courante du 2026-12-30 — HEAD `7177034`

Trois nouvelles exécutions Linux Release de
`dotnet run --project benchmarks/Libert.Benchmarks -c Release --no-restore`
sont conservées dans `/tmp/libert-benchmarks-current-pass-1.log` à
`/tmp/libert-benchmarks-current-pass-3.log`. Les fourchettes ci-dessous sont un
instantané distinct des passes historiques :

| Mesure | N=100 | N=1 000 | N=10 000 |
|---|---:|---:|---:|
| Transition atomique (ms) | 0,984–1,025 | 18,427–25,239 | 57,348–69,152 |
| Projection initiale (ms) | 0,466–0,501 | 2,509–2,810 | 68,644–74,019 |
| Allocations initiales (Kio/op) | 281,90–281,99 | 3 012,47–3 012,56 | 26 628,75–26 628,84 |
| Allocations de transition (Kio/op) | 492,08–492,17 | 4 705,01–4 705,16 | 43 216,64–43 218,73 |

Les trois passes Godot 4.8 Mono headless (`/tmp/libert-view-benchmark-current-pass-1.log`
à `-3.log`) donnent, avec/sans LOD, **6,893–6,904/6,893–6,898 ms en 2D** et
**6,896–6,908/6,903–6,913 ms en 3D**. Ces mesures ne valident ni un gain GPU ni un
seuil de rendu. Les seuils `MaxEntities`/`MaxDuration`, la politique de gel et
l'activation de `--dynamic-world` restent inchangés ; la calibration sur machine
cible reste ouverte.

La variabilité à `N=10 000` est un signal de calibration, pas un défaut fonctionnel
nouveau. Aucune valeur `MaxEntities`, `MaxDuration` ou de politique de gel
n'est activée par cette passe ; les seuils restent à calibrer sur la machine cible
et `--dynamic-world` reste opt-in.

### `ai.npc_objectives` — un `Execute`, N PNJ projetés

Instantané Linux Release du 2026-12-23, 15 itérations (7 à N=10 000) et 10
warmups, avec le fournisseur de proximité de l'hôte. Les allocations sont
mesurées sur le thread appelant ; ces valeurs ne sont ni des assertions de tests
ni des seuils universels.

| PNJ projetés | Médiane | Allocations |
|---|---:|---:|
| 100 | 172,40 µs | 0,07 Kio/tick |
| 1 000 | 1 748,20 µs | 0,07 Kio/tick |
| 10 000 | 5 558,50 µs | 0,07 Kio/tick |

Le scénario est rejoué par `NpcObjectiveBenchmarks` dans
`benchmarks/Libert.Benchmarks`. Les durées peuvent varier avec la machine et la
charge ; les allocations sont suivies comme signal de régression, pas comme un
budget temps réel.

### Ordonnanceur — un tick complet

| Systèmes | Coût par `Execute` |
|---|---|
| 10 | 7,0 µs |
| 50 | 6,5 µs |

### `ai.wander` : un `Execute`, par marcheur

| | N=100 | N=1 000 | N=10 000 |
|---|---|---|---|
| Avant (collision par `Zones.IsBlocked`) | 2,4 µs | 10,7 µs | 193 µs |
| Après (`ZoneIndex` lu une fois par tick) | 0,65 µs | 0,72 µs | 0,49 µs |

### Zones

Référence historique ; le couple avant/après du chantier d'index spatial est
donné en §5.1.

| | 100 zones | 1 000 zones |
|---|---|---|
| `Zones.At(un point)` | 19,5 µs | 168 µs |
| `Zones.Create` (contrôle de chevauchement) | 20,7 µs | 101 µs |

#### 5.1 Index spatial des zones — avant/après (2026-12-23)

| Mesure | Avant | Après |
|---|---:|---:|
| `Zones.At(un point)`, 100 zones | 20,20 µs | 1,00 µs |
| `Zones.At(un point)`, 1 000 zones | 170,70 µs | 1,30 µs |
| Vue historique `Zones.At` par PNJ, N=10 000 | 193,656 µs/PNJ (1 936 556,10 µs/image) | 0,090 µs/PNJ (895,40 µs/image) |
| Panneau de statut complet | 13,90 µs | 1,10 µs |
| `Zones.Create`, 1 000 zones (contrôle) | 59,70 µs | 49,10 µs |

Les valeurs « avant » sont lues dans `build/benchmarks-before.log`, les valeurs
« après » dans `build/benchmarks-performance-final.log` : médianes Release sur
le bac Linux, avec chauffage. La reconstruction après une mutation n'est pas
incluse dans ces médianes de requête. Le scénario de vue historique n'est plus
le chemin de `UpdateRoomNpcs`, qui utilise `_campBounds` ; il mesure l'impact de
la requête elle-même. Les autres familles du log final restent des mesures de
référence, pas des gains revendiqués.

### Locomotion des PNJ : `ai.wander`, une exécution (SES-024)

| | N=100 | N=1 000 | N=10 000 |
|---|---|---|---|
| `Execute` (un tick complet) | 0,059 ms | 0,70 ms | 4,25 ms |
| `Execute` (par PNJ) | 0,59 µs | 0,70 µs | 0,43 µs |

Le budget d'une mise à jour hôte reste 4 ms : à la cible de 1 000 entités (§3.2), l'errance prend environ 17 % de ce budget. À 10 000 PNJ elle le dépasse seule : au-delà de la cible, chantier de la Phase 5 comme le reste des grandes populations.

## 6. Ce que ce document ne fait pas

- Pas de seuils dans la suite de tests (ADR-0007) : la gate reste binaire et déterministe.
- Pas de promesse de date : les seuils décrivent des moments où **commencer** un chantier d'optimisation, pas des échéances.
- Le benchmark .NET ne mesure pas le rendu Godot. Le hook opt-in `--view-benchmark` mesure les frames hôte et, en mode fenêtré, `FramePostDraw` ; les seuils GPU restent à calibrer sur le matériel cible.
