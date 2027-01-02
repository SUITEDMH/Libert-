# Assets 3D : pipeline Mixamo vers Godot 4

**Version :** 1.0\
**Statut :** Proposé, non validé humainement\
**Date :** 2027-01-02\
**Dépendances :** ADR-0012, ADR-0001 (P5 : formats de données, P7 : Git LFS pour les gros assets)\
**Document parent :** ADR-0012 : mini-jeux, moteur générique

## 1. Licence et provenance

- **Mixamo** (Adobe) : personnages et animations gratuits avec un compte Adobe. Mixamo n'est **pas** une licence CC0 au sens strict : elle est régie par les conditions d'Adobe. Les conditions en vigueur doivent être relues et conservées avant toute diffusion.
- **Quaternius / Kenney** : licences annoncées comme CC0 par les auteurs, à vérifier pack par pack avant import. Les packs mêlant plusieurs licences ne sont pas admis sans relecture.
- **Drive** : les GLB existants restent la source des animaux et du cheval.

## 2. Personnages à récupérer

| Personnage | Source | Usage |
|---|---|---|
| Humanoïde T-pose (style réaliste niveau A) | Mixamo (ex. « Sven », « Michelle ») | joueur, PNJ |
| Cheval | `przewalskis-horse.glb` (Drive) + animations Mixamo cheval | combat monté, transport |
| Armes (blanche, arc, feu selon l'époque) | Quaternius / Kenney (licence vérifiée par pack) | `BoneAttachment3D RightHand` |
| Outils (arc, piège, outil de fabrication) | Quaternius / Kenney | activités 3D |

## 3. Animations à télécharger (Mixamo, « In Place » pour la locomotion)

**Personnage**
- Locomotion : Idle, Walking, Run, Sprint, Walk Backward, Strafe Left/Right, Turn Left/Right,
  Stop, Crouch, Jump, Fall, Land.
- Combat mêlée : Punch, Kick, Sword Slash (x3), Block, Dodge, Hit Reaction, Death, Knockout.
- Tir : Aim Idle, Fire, Reload, Aim Walk.
- Monté : Mount Horse, Dismount, Ride Idle, Ride Gallop, Ride Attack.
- Chasse : Bow Aim, Bow Shoot, Set Trap, Sneak, Search.
- Gestuelle : Gesturing (x6), Talking, Pointing, Explaining, Nod, Shake Head.
- Conduite : Driving Idle, Steering.

**Cheval** : Idle, Walk, Trot, Gallop, Rear, Fall.

## 4. Import Godot : réglages indispensables

1. **Format** : GLB de préférence (Godot 4 natif, pas de souci d'échelle/textures).
2. **Avancé → Skeleton3D → Retarget → BoneMap → SkeletonProfileHumanoid** : vérifier chaque os
   (les points magenta/rouges indiquent un os manquant ou en double).
3. **Root Motion** : sélectionner l'os racine (`root`/`Hips`) dans l'import, puis dans
   `AnimationTree` ; cocher « Root Motion Track ».
4. **Boucles** : Idle/Walk/Run en `Linear`, les actions en `None` (sinon la machine à états
   bloque ou coupe).
5. **Échelle/orientation** : pivot aux pieds, face **+Z** (glTF) → tourner la racine de 180° si
   besoin (Godot avance en −Z) ; échelle uniforme en mètres.
6. **AnimationLibrary** : importer un pack d'animations « en tant que bibliothèque d'animation »
   et le réutiliser sur tous les personnages humanoïdes.

## 5. Arborescence Godot cible

```
res://assets3d/
├─ personnages/
│  ├─ humain/humain.glb + lib_humain.tres
│  └─ cheval/cheval.glb + lib_cheval.tres
├─ animations/
│  ├─ locomotion.tres
│  ├─ combat_melee.tres
│  ├─ combat_feu.tres
│  ├─ monte.tres
│  ├─ chasse.tres
│  └─ gestes.tres
├─ armes/
│  ├─ épée.glb, arc.glb, fusil.glb, piege.glb
└─ manifeste_assets.json
```

## 6. Manifeste d'assets (à remplir au fil des téléchargements)

| Catégorie | Nom | Source | Licence | Fichier | Statut |
|---|---|---|---|---|---|
| Personnage | humain T-pose | Mixamo | Mixamo | `humain.glb` | à faire |
| Animations | locomotion | Mixamo | Mixamo | `lib_locomotion.tres` | à faire |
| Cheval | cheval | Drive (`przewalskis-horse.glb`) | Drive | `cheval.glb` | dispo |
| Animaux | 50 espèces | Drive | Drive | `Modeles_glb/*.glb` | dispo |
| Armes | arc, épée, fusil | Quaternius / Kenney | à vérifier | `armes/*` | à faire |

## 7. Contrôle qualité (checklist par animation)

- [ ] Boucle sans couture (jouer 3 fois).
- [ ] Pas de glissement des pieds (root motion + `RootMotionView`).
- [ ] Contact visuel au sol correct.
- [ ] Os bien mappés (pas de membre figé).
- [ ] Accessoire attaché à la main (pas fusionné au mesh).
- [ ] Échelle cohérente (mètres).
