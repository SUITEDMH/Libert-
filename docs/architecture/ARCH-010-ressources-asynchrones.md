# ARCH-010 — Préparation asynchrone des ressources de régions

**Statut :** contrat validé le 2026-12-30, implémentation et tests locaux terminés.<br>
**Périmètre :** préparation des fragments du `DynamicRegionStreamer`, pas chargement de scènes Godot.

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

## Tests

- `tests/Libert.Core.Tests/Threading/BoundedBackgroundWorkerPoolTests.cs` : concurrence, borne de file, priorité, annulation, token déjà annulé, arrêt et adaptation au nombre de cœurs.
- `tests/Libert.Composition.Tests/DynamicRegionAsyncPreparationTests.cs` : snapshot détaché, travail de codec hors thread, annulation sans mutation, borne d'entités, repli non bloquant, application sur le thread appelant, absence de référence Godot et conservation du chemin sans options. Les scénarios budgetés couvrent aussi report → retry sans doublon de worker et remplacement explicite par un focus plus récent, sans commit partiel.

## Preuves de cette passe

- .NET Debug : **1 456/1 456 tests**.
- .NET Release : **1 456/1 456 tests**.
- Godot Debug et Release : **0 avertissement, 0 erreur**.
- Godot headless `--dynamic-world --no-saves` : démarrage et premier tick verts.
- Godot headless `--resume-test --dynamic-world --no-saves` : **RÉUSSI, 2 vérifications**.

## Hors périmètre

Les états asynchrones des ressources, la calibration des seuils de transition/LOD, la politique de simulation ou de gel des zones lointaines, la validation Windows et la CI distante restent ouverts. Le LOD de présentation et les budgets atomiques optionnels sont décrits dans ADR-0010. L'activation par défaut du monde dynamique et le chargement asynchrone de scènes Godot ne sont pas décidés par cet ADR.
