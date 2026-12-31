# ARCH-010 — Préparation asynchrone des ressources de régions

**Statut :** préparation asynchrone existante ; projection en lecture seule des `ResourceNode` implémentée et testée localement le 2026-12-30.<br>
**Périmètre :** préparation des fragments et projection des ressources du `DynamicRegionStreamer`, pas chargement de scènes Godot.

## Décision

Le streaming dynamique reste activé uniquement par `--dynamic-world`. Lorsque le streamer est construit avec `DynamicRegionAsyncOptions`, il prépare en arrière-plan une capture détachée, son décodage, sa planification et l'encodage du fragment. Le tick logique et `DynamicRegionStreamer.Update` restent synchrones : aucun `await`, aucun attente bloquante du pool dans `Execute`.

Si aucun résultat prêt et encore valide n'est disponible, le chemin synchrone existant est conservé comme repli. Une transition reportée conserve sa préparation pour la même entrée ; un focus ou une version plus récent la remplace explicitement, et une préparation terminée n'est pas mise en file une seconde fois. Cette passe ne promet donc pas une transition entièrement asynchrone. Les budgets atomiques optionnels sont un contrat distinct (ADR-0010), pas une conséquence de `DynamicRegionAsyncOptions`.

## Contrats de threading et de données

1. **Snapshot détaché.** Sous le verrou de session, `CaptureRawState` copie les ids, métadonnées et tableaux de capture. Les composants sont immutables par la règle ARCH-006 ; un composant mutable ne peut pas être utilisé sur ce chemin. Le worker ne reçoit ni `EntityStore` vivant, ni archive vivante, ni objet Godot.
2. **Codecs du worker.** `DynamicRegionAsyncOptions.CodecFactory` doit produire un registre neuf pour chaque préparation. Les codecs utilisés sur ce chemin doivent être thread-safe. Fournir ce factory est l'assertion explicite de ce contrat ; sans cette garantie, `asyncOptions` ne doit pas être activé et le repli synchrone est conservé. Les erreurs de préparation sont optionnelles et retombent sur le chemin synchrone.
3. **Pool et travail bornés.** `BoundedBackgroundWorkerPool` limite la concurrence à `max(1, ProcessorCount - 1)` workers par défaut et borne la file d'attente. Il refuse une file pleine au lieu de croître sans borne. Chaque préparation accepte au plus 2 000 entités par défaut (`MaxEntitiesPerPreparation`) ; au-delà, elle est refusée et le repli synchrone est utilisé. Le pool expose les priorités haute pour le focus et basse pour le préchargement ; l'annulation est coopérative.
4. **Résultat détaché.** Le worker utilise son propre store et ses propres codecs pour encoder, restaurer, décoder, planifier et encoder le fragment. Il retourne une capture détachée, les IDs de la projection et le JSON sélectionné. Il ne touche jamais au store de session ou aux vues.
5. **Application principale.** Seuls les résultats complets, non annulés et encore associés à la génération, au focus et aux versions courante sont appliqués. Le commit réutilise le chemin atomique existant de restauration, déchargement, ordre et rollback. Les résultats obsolètes sont ignorés.
6. **Cycle de vie.** `RestoreState` invalide les préparations en cours. `StopAsync` annule le pool et attend la terminaison coopérative hors tick. Aucun worker n'appelle une API Godot.

## Projection des états des ResourceNode — 2026-12-30

`DynamicRegionStreamer.GetResourceNodeProjectionState` et
`GetResourceNodeProjectionStates` exposent une lecture typée de
`ResourceNodeProjectionState` : `Missing`, `Active`, `Archived`, `PendingLoad` et
`PendingUnload`. Les états `Pending*` prévisualisent le plan du focus configuré,
ou celui d’une transition atomique reportée ; ils ne prouvent pas qu’un worker ou
un commit est en cours. La lecture suit aussi une position de focus explicite
lorsqu’une transition reportée la porte.

Ces états sont calculés depuis les stores et `DynamicRegionPlanner`. Ils ne sont
ni un composant ajouté à `ResourceNode`, ni un codec, ni une donnée de sauvegarde.
Comme les autres lectures de capture, elles réconcilient l’archive avec les
écritures actives, mais ne modifient ni le store actif ni les quantités de ressources.

Les invariants sont inchangés : une récolte à zéro supprime l’entité et la
réconciliation de l’archive empêche sa résurrection ; `RegrowthSystem` ne voit que
les nœuds du store actif ; un nœud déchargé reste figé dans l’archive jusqu’à son
rechargement. Les versions de préparation obsolètes sont rejetées avant toute
application, y compris après une récolte ou une repousse.

La lecture unique utilise des accès directs aux stores en réutilisant le plan mis
en cache, sans balayage supplémentaire des composants ; la projection complète
énumère les deux stores et reste un outil de diagnostic, pas
un appel à chaque frame à grande population. Les mesures de calibration et leur
variabilité sont consignées dans ARCH-007 §5 (`ResourceProjectionBenchmarks`).

Ce contrat ne décide pas du chargement asynchrone des scènes Godot et ne change pas
l’activation opt-in de `--dynamic-world`.

## Tests

- `tests/Libert.Core.Tests/Threading/BoundedBackgroundWorkerPoolTests.cs` : concurrence, borne de file, priorité, annulation, token déjà annulé, arrêt et adaptation au nombre de cœurs.
- `tests/Libert.Composition.Tests/DynamicRegionAsyncPreparationTests.cs` : snapshot détaché, travail de codec hors thread, annulation sans mutation, borne d'entités, repli non bloquant, application sur le thread appelant, absence de référence Godot et conservation du chemin sans options. Les scénarios budgetés couvrent aussi report → retry sans doublon de worker, remplacement explicite par un focus plus récent, états `PendingLoad`/`PendingUnload` pendant un worker bloqué et rejet d’une préparation obsolète après récolte/repousse.
- `tests/Libert.Composition.Tests/DynamicRegionSystemFilteringTests.cs` : repousse active sans advancement de la ressource lointaine, archive figée, récolte à zéro sans résurrection, projection `Missing`/`Active`/`Archived` et focus explicite reporté.

## Preuves historiques de la passe de préparation asynchrone

Ces mesures précèdent le lot de projection des ressources et ne sont pas les totaux actuels.

- .NET Debug : **1 456/1 456 tests**.
- .NET Release : **1 456/1 456 tests**.
- Godot Debug et Release : **0 avertissement, 0 erreur**.
- Godot headless `--dynamic-world --no-saves` : démarrage et premier tick verts.
- Godot headless `--resume-test --dynamic-world --no-saves` : **RÉUSSI, 2 vérifications**.

## Preuves du lot de projection des ResourceNode — 2026-12-30

- Tests ciblés Release : **4/4**.
- .NET Debug : **1 460/1 460 tests**, dont Composition **190/190**.
- .NET Release : **1 460/1 460 tests**, dont Composition **190/190**.
- Godot Debug et Release : **0 avertissement, 0 erreur**.
- Campagne `HookCampaign` : **10/10 hooks verts**.
- Godot headless `--resume-test --dynamic-world --no-saves` : **RÉUSSI, 2 vérifications**.
- Windows et la CI distante ne sont pas validés par ce lot.

## Hors périmètre

La calibration des seuils de transition/LOD sur machine cible, la validation Windows et la CI distante restent ouverts. La politique de gel des zones lointaines est arbitrée le 2026-12-30 : le gel dans l'archive est conservé, sans rattrapage ni simulation différée ajoutés. Le LOD de présentation et les budgets atomiques optionnels sont décrits dans ADR-0010, distinct de ADR-0008. L'activation par défaut du monde dynamique et le chargement asynchrone de scènes Godot ne sont pas décidés par cet ADR.
