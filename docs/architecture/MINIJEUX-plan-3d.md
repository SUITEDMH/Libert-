# Plan 3D : combats, chasse, pièges, conduite, gestes

**Version :** 1.0\
**Statut :** Proposé, non validé humainement\
**Date :** 2027-01-02\
**Dépendances :** ADR-0012, docs/architecture/MINIJEUX-comparatifs-techniques.md

**Document parent :** ADR-0012 : mini-jeux, moteur générique

> Les identifiants D-xx et SYS-xx renvoient au cahier des charges du kit, hors dépôt.

Portée des décisions D-01/D-23 (activités en 3D à la 3e personne, un seul état partagé),
D-03 (niveau A), D-09 (l'habileté peut renverser un combat), SYS-ACT3D / SYS-COMBAT / SYS-TRANSPORT.

## 0. Ce que je peux et ne peux pas faire

**Je ne peux pas générer des modèles 3D rigged ni des animations naturelles** (pas d'outil de
modélisation/mocap dans cette enceinte). Ce que je livre :
- l'inventaire des modèles déjà sur le Drive,
- le **manifeste d'assets** (ce qu'il faut récupérer, où, sous quelle licence),
- la **pipeline d'import/retargeting** Godot (BoneMap, root motion, boucles),
- l'**architecture C#** prête à brancher (AnimationTree, IK, state machines, physique véhicule),
- les **données** des 2 séquences 3D (`conduite_pilotage`, `exploration_3d`).

**Ce qui doit venir d'une source extérieure** : les animations mocap (Mixamo, CC0) et les
personnages/horse/armes (Mixamo, Quaternius, Kenney, Poly). Voir `05_Assets_Mixamo.md`.

## 1. Inventaire 3D existant sur le Drive

| Ressource | État | Usage prévu |
|---|---|---|
| `Modeles_glb/*.glb` (animaux, dont `przewalskis-horse.glb`) | low-poly, statiques | animaux du monde, **cheval** pour le combat monté |
| `Modeles_3D/Animaux`, `Grands_singes`, `Corps_propres`, `Objets`, `Silhouettes` | sources | inventaire à vérifier |
| `Essai_personnage_homme_3D/LT_Essai_homme_3D.glb` | modèle humain de test | premier prototype 3D |
| `Liberte_Totale_Gestes_Godot_1/2.zip` | planches de gestes 2D | référence gestuelle |
| `Sprites` (personnages 192×192, 8 directions) | 2D | monde 2D |

Aucune animation n'est fournie avec ces GLB : **la locomotion devra venir de Mixamo** (ou
d'animations créées sur mesure).

## 2. Systèmes à construire (architecture)

### 2.1 Personnage 3D (SYS-ACT3D / SYS-CHAR)
```
CharacterBody3D
├─ CollisionShape3D
├─ MeshInstance3D (GLB + Skeleton3D)
├─ AnimationPlayer (AnimationLibrary humanoïde)
├─ AnimationTree (locomotion + états + couches additives)
├─ BoneAttachment3D "RightHand" (arme, arc, outil)
└─ CameraRig (3e personne, ressac, FOV dynamique)
```
- Locomotion : BlendSpace2D (avant/arrière/gauche/droite) + root motion.
- États : idle, marche, course, attaque, parade, esquive, rechargement, chute, mort.
- Couches additives : gestuelle de parole (haut du corps), visée (bras).

### 2.2 Combat (SYS-COMBAT)
- **Mêlée** : machine à états de combos, fenêtres d'annulation, parades, esquives, réactions,
  hitstop (60–90 ms), poussière/sang discrets (niveau A).
- **Armes à feu** : recul (additif bras), dispersion, rechargement, épinglage, ligne de tir.
  Époques concernées : à fixer avec le catalogue des époques.
- **Monté** : le cavalier est attaché au squelette du cheval ; le couple possède une locomotion
  propre, les attaques se jouent en couche additive. L'habileté du joueur reste décisive (D-09).
- **Chasse** : arc (posture, visée, tension, décoche), piège (pose, appât, visite différée),
  suivi/repérage. Le piège est une activité 3D : préparation → pose → diagnostic (choix du
  placard) → résultat différé.
- **Styles** : données (délais, portées, dégâts, école) ; pas de code en dur.

### 2.3 Conduite (SYS-TRANSPORT)
- Contrôleur raycast sur `RigidBody3D` avec assists (ABS, traction, stabilité, contre-brassage),
  120 Hz, centre de gravité bas : détail dans `02_Comparatifs_techniques.md`.
- Variante « monté » : paramètres propres (adhérence, inertie).
- Vérification : la conduite doit rester jouable **au clavier** (demande utilisateur).

### 2.4 Gestuelle de parole
- Couche additive haut du corps, déclencheurs contextuels, priorité aux actions du joueur.
- S'appuie sur les clips Mixamo « gesturing ».

## 3. Phasage proposé

| Phase | Livrable | Critère de réussite |
|---|---|---|
| P1 | Locomotion 3D + caméra + AnimationTree (avec Mixamo) | pas de glissement des pieds, transitions douces |
| P2 | Mêlée minimal (attaque, parade, réaction) | combat lisible, hitstop, retour locomotion |
| P3 | Cheval + attaque montée | cavalier solidaire, pas de glissement |
| P4 | Arc + piège (chasse) | tension progressive, piège jouable |
| P5 | Conduite (voiture/monté) | réaliste et jouable clavier |
| P6 | Gestuelle de parole | déclenchement contextuel, pas de conflit |
| P7 | Armes à feu + styles de combat | données-driven, époques respectées |

## 4. Risques

| Risque | Mitigation |
|---|---|
| Animations qui ne se retargetent pas | BoneMap + SkeletonProfileHumanoid, vérifier chaque os |
| Glissement des pieds | root motion + motion warping |
| Conduite « bancale » | assists + 120 Hz + gravité ×2–3 + centre de gravité bas |
| Combat illisible | hitstop court, télégraphie claire, pas de combos infinis |
| Budget Android | animation compressée, couches additives limitées, LOD |
| Contenu sensible (D-46) | aucune scène intime avant 18 ans ; réglages de contenu |

## 5. Prochaine action immédiate

1. Lire `05_Assets_Mixamo.md`, télécharger la liste d'animations et le personnage humanoïde.
2. Construire la scène P1 dans le projet Godot.
3. Brancher le personnage 3D au `CharacterBody3D` existant.
