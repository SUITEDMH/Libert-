# Matrice d’écart — moteur Libert et documentation canonique

**Revue :** 2026-12-30

**Base :** `feature/moteur-familles-jouables`, point de départ `8f6f6c5`

**Périmètre :** socle C# / Godot .NET et écarts avec les documents canoniques. Aucun nouveau contenu d’univers n’a été ajouté.

## Validations de cette passe

Les résultats ci-dessous sont des exécutions locales, pas une validation humaine Windows ni un run CI distant.

- `dotnet test Libert.sln` : **1 486/1 486 tests en Debug**, 0 échec (mesure courante après le durcissement des métadonnées de codec du 2026-12-30).
- `dotnet test Libert.sln --configuration Release` : **1 486/1 486 tests en Release**, 0 échec (mesure courante de ce correctif).
- Builds Godot `Debug` et `Release` : **0 avertissement, 0 erreur**.
- Campagne `HookCampaign` : **13/13 hooks verts** : collision, transition, activité, apparence, économie, événements, éditeur, monde, reprise, checkpoint, slots, sauvegardes nommées et longue course.
- Hooks complémentaires : social **10/10**, reprise portée **RÉUSSI (2 vérifications)**, activité **5/5**, reprise avec `--dynamic-world` **RÉUSSI (2 vérifications)**, sauvegardes nommées **21/21** en modes normal et dynamique.
- L’utilisateur a autorisé la CI distante et les benchmarks le 2026-12-30 ; les trois passes locales .NET et Godot sont consignées dans ARCH-007. Aucun run distant n’est encore revendiqué vert.

## Sources consultées

- Drive `02_Matrice_exigences_et_systemes.pdf`, v1.0 : responsabilités `SYS-*`, contrat `SYS-ACT3D` et zones de traçabilité à compléter.
- Drive `05_Specifications_techniques.pdf`, v1.0 : contrats/événements, résultats d’action explicites, sauvegardes, streaming et tests. Son exemple d’activité est indicatif, pas une API finale.
- Drive `Bible du jeu document maitre v1.3.pdf` : décisions et limites de contenu ; elles ne sont pas transformées en fonctionnalité implicite.
- Documents locaux `docs/architecture/ARCH-001` à `ARCH-010`, `docs/decisions/` et code `src/`, `godot/`, `tests/`.

Un document de référence décrit une exigence, pas une preuve d’implémentation. Les statuts `Proposée`, `À confirmer` et `Ouverte` restent ouverts tant que le porteur n’a pas arbitré.

## Lecture des statuts

- **Socle présent** : le mécanisme existe et ses tests passent, sans prétendre à toute la conformité canonique.
- **Partiel** : une implémentation existe, mais un ou plusieurs critères d’acceptation restent à couvrir.
- **Non repéré comme système dédié** : aucun module dédié n’a été identifié lors de cette revue ; ce n’est pas une preuve d’absence dans tout le dépôt.
- **À arbitrer** : le choix dépend d’une décision de conception, d’une mesure ou d’une validation humaine.

## Matrice des systèmes canoniques

| Système | Priorité canonique | État mesuré dans le code | Écart réel restant | Preuve ou arbitrage attendu |
|---|---|---|---|---|
| `SYS-CORE` | P0 | **Socle présent** : identifiants, résultats, événements, temps, store et tests. | Contrats publics et dépendances à consolider dans les ADR. | Tests sans univers chargé et revue des interfaces. |
| `SYS-DATA` | P0 | **Partiel** : catalogue JSON versionné, validation, éditeur, métadonnées et versions de définitions dans les captures. La catégorie `Activity` existe comme catégorie de contenu. | Localisation, import/export, traçabilité et sémantique d’exécution des activités ne sont pas implémentés. | Pack valide accepté, pack invalide refusé, références/provenance/version traçables. |
| `SYS-WORLD` | P1 | **Partiel avancé** : zones, terrains, collisions, échelles, régions, restauration partielle et streaming dynamique en mode `--dynamic-world`, avec budgets atomiques optionnels. | Carte générale/topologie complète et calibration des budgets de streaming restent à traiter ; l’activation par défaut est écartée. | Parcours entre zones, cohérence de la carte et mesure de transition. |
| `SYS-CLOCK` | P0 | **Socle présent** : horloge, boucle, ordonnanceur, pause, vitesse et captures. | Plusieurs mondes en veille et longues durées ne sont pas démontrés ; la longue course actuelle porte sur une session. | Horloge contrôlée, graine fixe, session active puis monde en veille. |
| `SYS-CHAR` | P1 | **Partiel** : identité, apparence, besoins, sprites, salle 3D et marqueur persistant `PlayerCharacter`. | Avatar modulaire, rigs, morphologie et parité complète 2D/3D restent à couvrir. | Même identité et même état avant/après transition, avec capture de contrôle. |
| `SYS-LINEAGE` | P2 | **Partiel** : parenté, familles, naissances, historique et premiers mécanismes de succession. | Génétique, grossesse, testament et succession complète ne sont pas couverts. | Transmission sur plusieurs générations et cas sans héritier. |
| `SYS-HEALTH` | P2 | **Partiel** : santé, besoins, vitalité, vieillissement et couplage besoins-santé. | Maladies, handicaps, grossesse et conséquences visuelles restent à couvrir. | Santé persistante et conséquences mesurables après rechargement. |
| `SYS-PERSONALITY` | P2 | **Partiel** : traits de personnalité et historique sélectionné avec codecs. | Mémoire, préférences et effet sur les décisions ne sont pas prouvés. | Un événement devient un souvenir et modifie un comportement attendu. |
| `SYS-REL` | P2 | **Partiel** : relations, appartenances, alliances et conflits avec codecs et restauration. | Historique relationnel, confiance, réputation et conséquences restent à compléter. | Relation persistante et historique après sauvegarde/rechargement. |
| `SYS-NPC` | P2 | **Partiel** : besoins, errance, walkers, rayon d’intérêt et gel des entités hors projection. | Objectifs, habitudes et simulation détaillée/intermédiaire/agrégée ne sont pas couverts. | Même résultat logique entre niveaux de simulation, avec invariants. |
| `SYS-POP` | P2 | **Non repéré comme système dédié** ; naissances et vieillissement basiques existent. | Migrations, mariages, épidémies et agrégation démographique restent à construire ou reporter. | Bilan démographique reproductible pour une région active. |
| `SYS-SOCIETY` | P3 | **Partiel** : familles, alliances et conflits existent ; ce n’est pas seulement une absence de module. | Institutions, droit, titres et politique restent à construire ou reporter explicitement. | Une décision politique a un effet persistant. |
| `SYS-ECON` | P2 | **Partiel** : stocks, échanges, gisements et repousse. | Demande, prix, monnaie, propriété, faillite et héritage restent à couvrir. | Le prix varie selon production, demande, saison ou événement. |
| `SYS-JOBS` | P2 | **Partiel** : occupation, métiers, compétences et contenus de métiers. | Carrières, formation, activités automatiques et résultats restent à compléter. | Un métier est ajoutable par données sans écrire de C#. |
| `SYS-ACT3D` | P1 | **Partiel** : salle 3D, transition, store partagé, gestes de la pierre et hook activité **5/5**, campagne historique **10/10**, campagne courante **13/13** ; contrats Core minimaux et ADR-0009 `Accepté` présents. | Exécuteur générique, effets différés et activité pilotée par les documents restent absents ; le branchement runtime reste à faire valider séparément. | Entrer, agir, quitter, puis retrouver un état 2D cohérent ; valider séparément l’exécuteur avant une activité par données. |
| `SYS-COMBAT` | P3 | **Non repéré comme module dédié.** | Combat direct, automatique, guerre et mobilisation restent à construire ou reporter. | Résolution directe et automatique avec les mêmes règles. |
| `SYS-TRANSPORT` | P3 | **Partiel basique** : pas et déplacement existent. | Montures, bateau, aviation, véhicules, services et itinéraires restent à couvrir. | Voyage refusé sans infrastructure requise, avec coût et durée calculés. |
| `SYS-LEARNING` | P3 | **Partiel basique** : compétences existent. | École, cours, examens et révision restent à construire. | Question adaptative issue d’un contenu validé. |
| `SYS-MAGIC` | P3 | **Non repéré** ; l’univers préhistorique actuel est réaliste. | Ne pas activer la magie par défaut ; définir plus tard une extension pour univers fantastiques. | Univers réaliste sans magie et pack fantastique optionnel. |
| `SYS-ART` | P1/P4 | **Partiel** : sprites du personnage, avatar et salle 3D existent. | Pack Drive, rigs, modularité, éclairage, licences et budgets niveau A restent à valider. | Inventaire des assets, provenance/licences et captures conformes à la charte A. |
| `SYS-STREAM` | P4 | **Partiel avancé** : streamer, archive complète, budgets atomiques optionnels, LOD/culling de présentation, benchmarks et projection en lecture seule des `ResourceNode` existent ; le chargement est actif manuellement avec `--dynamic-world`. | L’activation par défaut est écartée. La calibration des seuils hard sur machine cible reste ouverte ; le gel des zones lointaines est arbitré et conservé. Le chargement asynchrone des scènes Godot n’est pas décidé. | Benchmarks de transition et `--view-benchmark`, puis calibration sur la machine de référence. |
| `SYS-SAVE` | P0/P1 | **Partiel avancé** : SQLite v5, slots, `Checkpoint`, noms facultatifs, migration `default`, rétention isolée, versions de contenus, reprise par slot, identité du joueur persistante, workflows Godot F5/F6/F7 et sélection de reprise par slot. | Validation humaine Windows du parcours joueur reste ouverte. Les APIs legacy restent sur `default`. | Sauvegarde/rechargement sans perte, checkpoint distinct non destructif, renommage exact sans changement de reprise et validation humaine du parcours restant. |
| `SYS-TOOLS` | P0/P3 | **Partiel** : bibliothèque, CLI et panneau d’édition de contenu existent. | Import/export, documentation et traçabilité individuelle des activités/métiers restent à compléter. | Ajout d’un métier ou événement sans écrire de C#. |
| `SYS-QUALITY` | P0 | **Socle présent** : 1 486 tests Debug/Release, builds Godot 0/0, campagne 13/13 et trois passes de benchmarks locales après le durcissement des métadonnées de codec du 2026-12-30. | Run CI distant à confirmer ; licences et validation Windows restent à compléter. La calibration des seuils hard sur machine cible demeure distincte. | CI validée avec l’autorisation donnée, benchmarks reproductibles, puis validation Windows. |
| `SYS-OPS` | P4 | **Partiel** : checklist Windows et validations Linux existent. | Validation Windows, packaging et crash reports ne sont pas faits. | Build Windows reproductible et essai sur configuration réelle. |

## Constats transverses importants

1. **Frontière Godot / logique** : les pas, interactions de pierre, familles et identité du joueur passent par des cas d’utilisation testés. Des écritures de création, de réconciliation et de hooks restent directes dans l’hôte ; leur encapsulation progressive reste un chantier.
2. **Prototype vertical** : la carte 2D, le personnage, la salle 3D, les gestes de la pierre et la sauvegarde/reprise existent. Le hook activité est automatisé dans la campagne. Les contrats génériques `ActivityDefinition`, `ActivityContext` et `ActivityResult` existent séparément dans Core et ne valent pas exécuteur runtime.
3. **Identité du joueur** : les nouvelles sauvegardes portent `character.player` sur l’entité. La reprise utilise cet identifiant stable, même si un PNJ porte le même nom. Une sauvegarde legacy sans marqueur n’est acceptée que si le nom legacy est unique ; elle est migrée au prochain enregistrement. Un nom absent ou ambigu est refusé.
4. **Streaming** : le code dynamique présent dans `DynamicRegionStreamer` et ses tests n’est plus une dette d’absence. Il est opt-in dans Godot (`--dynamic-world`), avec activation manuelle documentée dans ARCH-009 ; l’activation par défaut est écartée. Les budgets atomiques optionnels et le LOD de présentation sont décrits dans ADR-0010, distinct de ADR-0008. L’API de projection des `ResourceNode` est documentée dans ARCH-010 ; les niveaux de simulation restent à décider.
5. **Sauvegarde** : le socle SQLite v5, les slots, le checkpoint, les noms facultatifs, F5/F7 et la sélection de reprise par slot sont implémentés avec migrations et tests de non-destruction. La validation humaine du parcours joueur reste à faire.
6. **CI et plateformes** : les tests locaux sont verts ; la CI et les benchmarks ont été autorisés le 2026-12-30, mais aucun run distant n’est confirmé vert. La validation Windows reste manuelle.

## Increments de cette revue

| Lot | Résultat | Validation locale |
|---|---|---|
| Identité du joueur persistante | Ajout de `PlayerCharacter`, codec `character.player`, création transactionnelle, résolution par identifiant et fallback legacy strict. | Tests ciblés Characters **5/5**, Composition **6/6** (dont les trois scénarios SQLite), suite complète **1 376/1 376** Debug et Release. |
| Campagne d’activité | Ajout du hook `--activity-test` à `HookCampaign`. | Tests HookCampaign **8/8**, campagne **10/10**. |
| Contrats d’activité | Ajout des types Core minimaux et de l’ADR-0009, sans contenu ni exécuteur ; statut initial `Proposé`, puis `Accepté` après validation du porteur le 2026-12-30. | Tests `ActivityContractTests` **5/5**. |
| Slots et checkpoint | Schéma SQLite v4, migration `default`, rétention par slot, reprise isolée et checkpoint hors rétention. | Tests persistence ciblés **45/45**, tests Composition ciblés **38/38**. |
| Fondations de capture | Champs d’enveloppe JSON inconnus refusés à la racine, sur l’entité et sur le composant, sans écriture partielle ; classes de stockage SQLite vérifiées sur huit cas altérés ; reprise relue avec `SnapshotId + SlotId` et comparaison des métadonnées. | `EntityStoreSystemTests` **23/23**, robustesse ciblée **30/30**, persistence **85/85**, suite complète **1 376/1 376** Debug et Release. |
| Validation des identifiants de liste | Refus d’un `SessionId` vide dans toutes les surcharges de `ListAsync`, avec `persistence.invalid_session_id`, sans changer `null` pour toutes les sessions. | `SqliteSessionSnapshotStoreTests.List_RejectsAnEmptySessionId`, persistence **86/86**, suite complète **1 377/1 377** Debug et Release. |
| Sauvegarde physique | `BackupAsync` produit une copie SQLite en ligne indépendante, refuse une destination existante ou la source, et retourne un refus pour un parent invalide sans destination partielle. | `BackupAsync_CreatesAnIndependentConsistentDatabase`, `BackupAsync_RefusesAnExistingDestinationWithoutChangingIt`, `BackupAsync_RefusesTheSourceDatabase`, `BackupAsync_WithAnInvalidDestinationParent_ReturnsAFailure` ; persistence **90/90**, suite complète **1 381/1 381** Debug et Release. |
| Contrôle d’intégrité SQLite | `InitializeAsync` exécute `PRAGMA integrity_check` avant migration ou WAL et refuse une page de données corrompue avec `persistence.database_initialize_failed`. | `CrashResumeAdversarialTests.Initialize_RefusesCorruptedDataPagesInsteadOfAcceptingThem` ; persistence **91/91**, suite complète **1 382/1 382** Debug et Release. La récupération automatique reste ouverte. |
| Capture de projection active | `EntityStoreSystem.EncodeSelectedState` filtre une capture décodée et `DynamicRegionStreamer.CaptureActiveState` produit le fragment du focus sans modifier le store actif. | `EntityStoreSystemTests.EncodeSelectedState_FiltersEntitiesAndRefusesMissingSelection`, `DynamicRegionStreamerTests.CaptureActiveState_WritesOnlyTheProjectionAndKeepsTheCompleteArchive` ; Simulation **273/273**, Composition **146/146**, suite complète **1 384/1 384** Debug et Release. La capture complète de l’archive reste inchangée. |
| Durcissement adversaire des captures sélectionnées | Les captures décodées avec doublons, métadonnées impossibles ou valeurs invalides sont refusées ; les exceptions de codec deviennent des `Result`. | `EntityCaptureSelectionAdversarialTests` **5/5**, Robustesse **148/148**, suite complète **1 389/1 389** Debug et Release. |
| Budgets de transition et LOD | Reports atomiques optionnels, compteurs de travail reporté, remplacement explicite du focus, retry async sans doublon, carrés/points 2D et cubes/plans 3D, benchmarks .NET et Godot. | Mesure historique de ce lot : Composition **186/186**, World **136/136**, suite complète **1 456/1 456** Debug et Release ; builds Godot **0/0**, campagne **10/10**, reprise dynamique **2 vérifications**. Seuils hard encore à calibrer. |
| Projection des états des ResourceNode | API de lecture `Missing`, `Active`, `Archived`, `PendingLoad`, `PendingUnload`, sans état persisté ; récolte à zéro, repousse active, archive figée, focus explicite et préparations obsolètes couverts. | Ciblés Release **4/4**, Composition **190/190**, suite historique **1 460/1 460** Debug et Release ; builds Godot **0/0**, campagne historique **10/10**, reprise dynamique **2 vérifications**. ARCH-010 ; Windows et CI distante non validés. |
| Checkpoint Godot | Workflow F6 dans le slot `checkpoint`, writer dédié, base de test isolée, version de production et restauration sans modifier le slot `default`. | Hook checkpoint vert en modes normal et `--dynamic-world` ; campagne historique **12/12**, builds Godot **0/0**, suite historique **1 460/1 460** Debug et Release. Windows et CI distante non validés. |
| Sélection des slots Godot | Panneau de reprise avec choix exact, recherche par `SaveSlotId`, déduplication et refus sans fallback ; écritures default et checkpoint inchangées. | Hook `--slots-test` **20/20 vérifications**, campagne historique **12/12**, builds Godot **0/0**, suites .NET historiques **1 460/1 460** Debug et Release. Validation humaine Windows non validée. |
| Sauvegardes nommées et historique | Schéma SQLite v5, nom facultatif, writer nommé, F5/F7, renommage exact et test de reprise après renommage ; récupération des backups v5 corrigée. | Tests ciblés **24/24** persistence et **5/5** Composition, suites .NET **1 477/1 477** Debug et Release, builds Godot **0/0**, hook **21/21** en modes normal et dynamique, campagne **13/13**. Validation humaine Windows non validée. |
| Index de tick maximal | `SimulationLoop.Update` retourne `simulation_loop.tick_index_overflow` au lieu de lever `OverflowException` à `initialTickIndex == long.MaxValue` avec un tick en attente ; aucun tick, avancement d’index ni consommation du temps en attente. | Test `Update_MaxTickIndexReturnsFailureWithoutExecutingTick` : rouge attendu puis vert, `SimulationLoopTests` **23/23** ; suites Debug/Release **1 479/1 479**, builds Godot **0/0**, campagne **13/13** (`/tmp/libert-loop-index-red.log`, `/tmp/libert-loop-index-green.log`, `/tmp/libert-loop-final-*`, `/tmp/libert-loop-campaign.log`). Correctif publié dans `6cabc6a` ; Windows et CI distante non validés. |
| Chronologie des captures | La validation combinée `instant + pending + fraction` refuse une chronologie au-delà de `long.MaxValue` à la restauration, à l’écriture SQLite et à la lecture JSON ; les captures invalides ne sont ni initialisées ni écrites, et le format du payload reste inchangé. | Rouges/verts : `/tmp/libert-restore-timeline-red-2.log`, `/tmp/libert-restore-timeline-green.log`, `/tmp/libert-capture-writer-timeline-red.log`, `/tmp/libert-capture-writer-timeline-green.log`, `/tmp/libert-capture-parser-timeline-red.log`, `/tmp/libert-capture-timeline-targeted-green.log` ; suites Debug/Release **1 482/1 482**, builds Godot **0/0**, campagne **13/13**. Windows et CI distante non validés. |
| Captures décodées malformées | `RestoreSelected` valide la structure avant le pré-traitement et retourne `entity.restore_invalid_state` pour une liste, une entité, des composants ou un codec nuls, sans exception échappée ni mutation. | Test `AMalformedDecodedCapture_IsReturnedAsAResultInsteadOfEscaping` : rouge `/tmp/libert-decoded-structure-red.log`, vert `/tmp/libert-decoded-structure-green.log`, rollback `/tmp/libert-decoded-structure-regression-green.log` ; suites Debug/Release **1 483/1 483**, builds Godot **0/0**, campagne **13/13**. Windows et CI distante non validés. |
| Planification régionale | `WorldRegionRestore.CreateGraph` refuse une capture décodée malformée avec `entity.restore_invalid_state`, au lieu de lever une `NullReferenceException`, sans modifier le store cible ni la sélection géographique. | Test `RestoreRegion_WithMissingDecodedEntityList_ReturnsFailureWithoutMutation` : rouge `/tmp/libert-region-decoded-red.log`, vert `/tmp/libert-region-decoded-green.log`, `WorldRegionRestoreTests` **14/14** ; suites Debug/Release **1 484/1 484**, builds Godot **0/0**, campagne **13/13**. Windows et CI distante non validés. |
| Métadonnées de codec adversariales | Une entrée `IComponentCodecEntry` dont `ComponentType` lève une exception pouvait faire échapper `InvalidOperationException` à `RestoreSelected` et `WorldRegionRestore.CreateGraph`. Les validations sont maintenant contenues dans `entity.restore_invalid_state`, avant toute mutation. | Rouges `/tmp/libert-codec-metadata-red.log` et `/tmp/libert-region-codec-metadata-red.log` ; verts `/tmp/libert-codec-metadata-green.log` et `/tmp/libert-region-codec-metadata-green.log` (1/1 chacun) ; suites Debug/Release **1 486/1 486**, builds Godot **0/0**, campagne **13/13**, reprise dynamique **2 vérifications**. Correctif local validé ; push et run CI à confirmer. |

Les increments antérieurs de cette revue étaient locaux. Les changements sont suivis par Git ; aucun workflow GitHub n’a été activé à ce stade.

## Arbitrages requis avant les prochains lots

Ces points ne sont pas des décisions validées par supposition :

- **Activités** : faire valider les signatures de l’ADR-0009 et ses limites, puis seulement brancher une activité pilotée par les documents.
- **Sauvegardes** : la v5, la migration `default`, les noms facultatifs, le checkpoint, F5/F6/F7 et la sélection de slots sont implémentés et testés headless ; faire valider le parcours joueur sur Windows. `ARCH-004` reste `Proposé`.
- **Streaming** : conserver `--dynamic-world` en opt-in et ne pas l’activer par défaut ; la calibration des budgets hard sur machine cible reste une mesure distincte, et le gel des zones lointaines est arbitré et conservé. Le LOD de présentation ne modifie pas la sélection de simulation.
- **Plateformes/CI** : validation Windows humaine ; CI et benchmarks ont été autorisés le 2026-12-30, avec un run distant encore à confirmer.

## Vérification obligatoire après chaque increment

1. Relire le diff et vérifier qu’aucun changement hors périmètre n’a été introduit.
2. Exécuter les tests ciblés du système modifié.
3. Exécuter `dotnet test Libert.sln` en Debug et Release.
4. Compiler Godot en Debug et Release sans avertissement ni erreur.
5. Rejouer la campagne de hooks et les hooks nouvellement ajoutés.
6. Faire une validation Windows lorsqu’un rendu, une transition ou une sauvegarde est concerné.
7. Ne pas pousser vers `main`, fusionner autonomement ou relancer les workflows sans validation/autorisation explicite.
