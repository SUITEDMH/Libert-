# ADR-0010 — Budgets de transition et LOD de présentation

**Statut :** Périmètre accepté ; calibration initiale proposée  
**Date :** 2026-12-30  
**Décisions associées :** ADR-0007, ARCH-002 §8.4, ARCH-007, ARCH-009, ARCH-010

## Contexte

Le streaming dynamique et le rendu sont deux chemins de travail différents. Le
premier change la projection active entre l'archive complète et le store de
simulation ; le second choisit seulement ce que Godot dessine. Le budget hôte
existant de 4 ms et son maximum de 8 ticks ne mesurent pas une transition et ne
constituent pas un budget par système.

## Décision

1. **`--dynamic-world` reste opt-in.** La sélection de simulation et le tick
   logique synchrone sont inchangés. Aucun worker ne touche à Godot.
2. **Les budgets de transition sont optionnels.** `DynamicRegionTransitionOptions`
   est fourni au `DynamicRegionStreamer`; l'absence d'options conserve le
   comportement historique. `MaxEntities` borne le nombre d'entités d'un commit
   atomique. `MaxDuration` exige un `EstimateDuration`, car la décision de report
   doit avoir lieu avant toute mutation.
3. **Un report est atomique.** Si le travail proposé dépasse le budget, aucune
   insertion ou suppression n'est faite dans le store actif. `DynamicRegionUpdate`
   retourne `Deferred`, les compteurs `PendingLoadedEntities` et
   `PendingUnloadedEntities`, la durée mesurée et l'estimation éventuelle. Une
   demande de focus plus récente remplace explicitement l'ancienne avec
   `SupersededPendingTransition`; elle n'est pas présentée comme étant appliquée.
   Un commit déjà appliqué qui dépasse la durée réelle est signalé par
   `BudgetExceeded`, sans rollback artificiel. Le budget hard porte sur l'admission
   du commit atomique de chargement/déchargement. `Duration` mesure la tentative
   synchrone de projection, préflight inclus ; `EstimatedDuration` est l'estimation
   du commit. La préparation worker et sa planification optionnelle sont des mesures
   distinctes, non incluses dans ce chronomètre. Le report est en mémoire et est
   réévalué au prochain `Update`, avec ses compteurs visibles.
4. **Le LOD ne mute ni le store ni l'archive.** `PresentationDetailRules` est une
   règle pure de distance de Chebyshev, avec repli fail-open sans focus lisible.
   Le culling reçoit son rayon comme argument de vue ; il ne réécrit pas la
   projection de simulation.
5. **Deux représentations sont choisies par le porteur :** carré 12 px proche et
   point 4 px lointain sur la carte (PNJ et buissons), cube 3D proche et plan
   horizontal lointain dans la salle. Les positions restent inchangées. Le rayon
   de culling de présentation initial est copié de `simulation_radius_cells`, mais
   reste un paramètre indépendant du streaming. Le rayon de détail initial est
   `max(1, _presentationRadiusCells / 2)` ; c'est une convention visuelle
   provisoire, pas un seuil CPU universel.
6. **Les mesures restent hors des tests.** Aucun test n'assert une durée. Les
   benchmarks .NET mesurent les transitions, la projection initiale, les allocations
   managées et la règle de vue ; le hook Godot `--view-benchmark` mesure les frames
   avec et sans LOD.

## Commandes de mesure

```text
dotnet run --project benchmarks/Libert.Benchmarks -c Release
godot --headless --path godot -- --view-benchmark --dynamic-world --no-saves
```

En headless, le hook utilise `ProcessFrame`, car `FramePostDraw` n'y est pas
émis. Sous Xvfb/fenêtré, il utilise `FramePostDraw` :

```text
xvfb-run -a godot --path godot -- --view-benchmark --dynamic-world --no-saves
```

## Calibration initiale — instantané, pas seuil universel

Machine : bac Linux `e2b.local`, x86_64, Intel Xeon 2,60 GHz, .NET SDK 10.0.405,
configuration Release. Les médianes de transition ci-dessous mesurent une bascule
atomique entre deux régions de `N` entités chacune ; le setup n'est pas chronométré.

| Entités par région | Médiane de transition |
|---:|---:|
| 100 | 961,60 µs (0,962 ms) |
| 1 000 | 10 797,20 µs (10,797 ms) |
| 10 000 | 60 062,80 µs (60,063 ms) |

La règle pure de culling/LOD, foyer lu une fois, donne les médianes totales
suivantes sur le même bac : 16,10 µs pour 100 entités, 166,30 µs pour 1 000 et
1 034,40 µs pour 10 000. Ces valeurs mesurent la sélection, pas le dessin Godot.

`StreamingCalibrationBenchmarks` ajoute la projection initiale depuis le store
complet et les allocations managées de `Update`. Les fourchettes de deux passes
isolées sont consignées dans ARCH-007 §5. Les allocations ne mesurent pas la
mémoire résidente et ne constituent pas un seuil de chargement ou de mémoire.

Passe Godot sous Xvfb avec Mesa llvmpipe (petit scénario de trois PNJ visibles) :

| Vue | Avec LOD | Sans LOD | Visibles / détaillés avec LOD |
|---|---:|---:|---:|
| 2D | 17,716 ms | 14,522 ms | 3 / 1 |
| 3D | 10,160 ms | 9,356 ms | 3 / 1 |

Sans LOD, les compteurs de détails sont 4 en 2D (PNJ et buissons) et 3 en 3D.
Ces frames incluent l'ordonnancement du moteur et un renderer logiciel ; le petit
échantillon ne démontre aucun gain et ne valide aucun seuil GPU. Les mesures sont
à refaire sur la machine de référence et avec une population représentative.

## Seuils à calibrer

- Le budget hôte existant reste **4 ms / 8 ticks maximum par mise à jour**. Une
  médiane de transition supérieure à 4 ms sur ce bac est un signal de revue, pas
  la preuve d'un budget de transition validé.
- Les valeurs `MaxEntities`, `MaxDuration` et la fonction d'estimation ne sont pas
  activées par défaut dans Godot. Elles seront calibrées avec des runs répétés sur
  la machine cible avant activation ; aucune valeur universelle n'est inventée.
- `SystemDescriptor` ne reçoit pas encore de budget temps d'exécution : sa
  sémantique reste volontairement à profiler.

## Conséquences

Les tests couvrent le report atomique, la reprise, le remplacement explicite du
focus et les règles de distance. Les tests asynchrones couvrent aussi le report
d'une préparation terminée, son retry sans doublon de worker et son remplacement
par un focus plus récent, sans commit partiel. Les benchmarks fournissent les
données de calibration. Les états asynchrones des ressources, la politique de
simulation des zones lointaines et la validation sur matériel de référence restent
des chantiers distincts.
