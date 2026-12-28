# ADR-0008 — Décisions du modèle du monde multi-échelles

**Statut :** Accepté\
**Date :** 2026-12-23\
**Document concerné :** ARCH-008 — Modèle du monde multi-échelles\
**Dépendances :** ARCH-001, ARCH-004, ARCH-006, ARCH-007

## Contexte

Le moteur possède déjà des zones hiérarchisées, des bornes en unités abstraites,
une collision et des captures de session. Le chantier « zones multi-échelles »
ne doit pas changer ces comportements actuels ni dupliquer la simulation
d'une entité. Le porteur a validé la base de ARCH-008, puis a choisi les
orientations ci-dessous. Deux points lui ont été délégués : la politique des
positions fractionnaires et la règle legacy.

## Décisions proposées

| # | Décision | Justification |
|---|---|---|
| 1 | L'échelle est portée par chaque `Zone`, pas par une entité de session ou une configuration globale. | Cela permet des détails différents par territoire tout en conservant une lecture locale simple. |
| 2 | `WorldPosition` et `ZoneBounds` restent exprimés en unités monde canoniques. L'échelle décrit la projection locale, pas une seconde géométrie. | Les collisions, `At`, les déplacements et les sauvegardes existantes restent cohérents sans migration de géométrie. |
| 3 | Le facteur stocké est `WorldUnitsPerCell`, strictement positif et fini. | C'est la direction demandée par le porteur ; elle facilite la projection d'une cellule locale vers le monde. |
| 4 | Une région possède ses propres bornes et son état de simulation. | Cela répond au choix du porteur, tout en interdisant de simuler deux fois les mêmes entités. |
| 5 | Les conversions sont exactes uniquement. Aucun arrondi implicite n'est accepté. | Un arrondi silencieux changerait les collisions, les positions et les captures ; un refus explicite est plus sûr et plus rapide à valider. |
| 6 | Une conversion dont le résultat monde n'est pas un entier représentable est refusée avec un code `world.coordinate_not_representable` ou `world.coordinate_overflow` (codes proposés). | Cela préserve la représentation `long` de `WorldPosition` et évite une dérive numérique. |
| 7 | Les zones legacy sans échelle sont lues avec une échelle identité de `1` monde par cellule. | Cette règle explicite préserve les sauvegardes existantes et leur comportement ; elle n'est pas une interprétation silencieuse. |
| 8 | Les nouvelles captures écrivent l'échelle ; les anciens documents de contenu restent lisibles avec des champs optionnels absents. | Cela conserve la compatibilité tout en rendant l'état nouveau explicite lors de la prochaine écriture. |
| 9 | Le format de contenu reste en version 1 avec des champs optionnels strictement validés. | C'est le choix du porteur. Si une nouvelle catégorie ou un changement de sémantique lisible est indispensable, le chantier s'arrête pour révision au lieu de prétendre rester compatible. |
| 10 | Les conversions et les index d'échelle sont mesurés séparément dans les benchmarks. | La performance reste une mesure datée, pas une assertion de durée dans les tests (ADR-0007). |

## Règles de conversion retenues

- Les positions canoniques et les bornes de zone restent en unités monde.
- Une position locale est projetée vers le monde avec le facteur de sa zone.
- Le résultat doit être exact et représentable dans `WorldPosition` ; sinon la
  conversion est refusée, sans écriture partielle.
- La projection inverse peut produire une coordonnée locale fractionnaire, mais
  elle doit elle-même être convertible sans perte ; sinon elle est refusée.
- La valeur legacy `1` signifie une cellule locale égale à une unité monde.

## Compatibilité

- Les captures et documents existants sans échelle restent lisibles selon la
  règle legacy explicitement consignée ici.
- Les nouvelles données sont optionnelles dans le format v1, mais toute valeur
  présente est validée strictement.
- Aucun changement de `godot/content/prehistoire.json` n'est autorisé dans ce
  seul ADR ; il suivra la spécification et ses tests.
- La restauration partielle par zones et le chargement dynamique ne sont pas activés par
  ces décisions. Le socle de restauration par région est traité séparément dans ARCH-009.

## Critères de validation de l'ADR

1. ARCH-008 est mis à jour pour refléter ces décisions.
2. Les scénarios `SCALE-001` à `SCALE-013` sont repris dans les tests à écrire.
3. Les fixtures legacy prouvent la règle d'échelle identité.
4. Les conversions exactes et leurs refus sont testés sans Godot.
5. Les tests complets Debug/Release, les benchmarks et la validation Windows sont exécutés
   après l'implémentation.

## Statut

Ce document est **Accepté** : il consigne les choix et recommandations validés.
L'implémentation pure des coordonnées peut commencer ; les autres étapes restent
soumises aux tests et aux gates correspondants.
