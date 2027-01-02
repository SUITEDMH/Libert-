# Comparatifs techniques : conduite, animation, combat

**Version :** 1.0\
**Statut :** Proposé, non validé humainement\
**Date :** 2027-01-02\
**Dépendances :** ADR-0001 (Godot 4.8 .NET, .NET 10, renderer Compatibility)\
**Document parent :** ADR-0012 : mini-jeux, moteur générique

> Recherche et recommandations. Rien de ce document n'est implémenté. Les versions d'API
> citées proviennent de sources externes et doivent être revérifiées sur Godot 4.8 avant
> tout code de production.

## 1. Conduite réaliste

| Approche | Réalisme | Jouabilité clavier | Coût | Verdict |
|---|---|---|---|---|
| `VehicleBody3D` natif | moyen (glisse facilement) | bonne | faible | point de départ seulement |
| `RigidBody3D` + suspension par raycast + assists | élevé | bonne avec assists | moyen | **recommandé** |
| Simulation complète (pneus « brosse », embrayage, différentiel, thermique) | très élevé | difficile | élevé | réserve pour plus tard |
| Arcade (kart, couple direct) | faible | excellente | faible | à écarter pour ce projet |

### Recommandation

Un contrôleur à raycasts sur `RigidBody3D`, avec des assists réglables (ABS, traction,
stabilité, contre-braquage, boîte automatique). Sources de référence consultées :

- Un contrôleur de véhicule Godot 4 fondé sur la physique par raycast, avec assists de
  direction, traction et ABS, et un calcul automatique des ressorts et amortisseurs
  ([DAShoe1/Godot-Easy-Vehicle-Physics](https://github.com/DAShoe1/Godot-Easy-Vehicle-Physics)).
- Notes de portage vers l'API Godot 4 : `intersect_ray`, `apply_force` au point
  d'application, vitesse locale au point, centre de masse personnalisé, amortissement
  linéaire remis à zéro ([Vehicle fundamentals](https://vehicle-fundamentals.prototypeeverything.com/together/porting/)).
- Un modèle de pneu « brosse », Ackermann, barres antiroulis et transmission, cadencé à plus
  de 120 ticks par seconde ([Yashveer75021/Godot-car-controller](https://github.com/Yashveer75021/Godot-car-controller)).
- Pour les genres de course, `VehicleBody3D` est classé « arcade » et le raycast personnalisé
  « simulation » ; la gravité est souvent majorée de 2 à 3 fois, avec un centre de masse bas
  ([skill godot-genre-racing](https://github.com/thedivergentai/Game-Dev-Agentic-Skills/blob/main/skills/godot-genre-racing/SKILL.md)).

Règles d'implémentation à retenir (à valider en prototype) :

- fréquence de physique élevée (au moins 120 Hz) : le comportement dépend du pas ;
- centre de masse bas, personnalisé ;
- amortissement : prévoir traînée et résistance au roulement, sinon la voiture ralentit sans
  freiner ;
- mettre à jour les raycasts avant de lire la suspension ;
- le réalisme ne doit pas primer sur le plaisir de jeu : les assists restent réglables.

**Hypothèse à vérifier** : le comportement exact des raycasts à haute vitesse et la
nécessité d'une mise à jour explicite sous Godot 4.8.

## 2. Mouvements 3D naturels

### 2.1 Root motion

Le déplacement vient de l'animation, pas du code, pour éviter le glissement des pieds. Le
delta de la piste racine est appliqué au `CharacterBody3D` à chaque image
([Godot AnimationTree](https://docs.godotengine.org/en/4.0/tutorials/animation/animation_tree.html),
[guide root motion](https://bitsoulhosting.com/marketplace/blog/root-motion-game-characters-blender-unity-unreal-godot)).

### 2.2 AnimationTree plutôt que `play()` manuel

Machine à états et `BlendSpace2D` pour la locomotion, fondus de 0,15 à 0,25 s, `OneShot` pour
les coups ([guide AnimationTree](https://bitsoulhosting.com/marketplace/blog/godot-4-animationtree-statemachine-blendspace2d-guide)).

### 2.3 Motion Matching

Le plugin [panfillich/godot-motion-matching](https://github.com/panfillich/godot-motion-matching)
construit une base de poses à partir de clips et choisit la pose la plus proche à chaque
image. Intéressant quand la bibliothèque de locomotion devient riche. Prérequis : clips
avec root motion et os racine au niveau des pieds. **Pas avant** que la bibliothèque Mixamo
soit en place.

### 2.4 Retargeting

Un `BoneMap` avec le profil humanoïde Godot normalise les noms d'os (`mixamorig:` pour
Mixamo), puis une bibliothèque d'animations est partagée entre personnages
([référence retargeting](https://playermotion.games/answers/godot-retarget-with-bonemap)).
Sans `BoneMap`, chaque os doit être vérifié à la main.

### 2.5 IK et accessoires

Mains sur une arme, pieds sur terrain irrégulier, pose sur un cheval : utiliser l'IK et
fixer les accessoires avec `BoneAttachment3D` sur la main. **Hypothèse à vérifier** : le nom
et la disponibilité exacts du nœud d'IK pour Godot 4.8.

## 3. Combat

| Sous-système | Approche | Points de fluidité |
|---|---|---|
| Mêlée | machine à états, combos, fenêtres d'annulation | figement court à l'impact, retour à la locomotion rapide |
| Armes à feu | recul, dispersion, rechargement | recul sur le bras (IK), reprise de visée douce |
| Monté | locomotion du cheval, couches additives pour le cavalier | attache au squelette, pas de glissement |
| Chasse | arc et piège : posture, visée, relâchement | tension progressive, pas de saut de caméra |
| Styles | données (délais, portées, dégâts, école) | un style = des paramètres, pas du code en dur |

Règle du projet : l'habileté du joueur peut renverser un combat mal engagé (règle de design du cahier des charges du kit, hors dépôt). Donc
fenêtres de parade précises, jamais d'automatisme qui retire le skill.

## 4. Gestes des mains pendant la parole

- couche additive sur le haut du corps, au-dessus de la locomotion ;
- déclencheurs contextuels (accent, question, ordre, négociation), pas de boucle aléatoire ;
- priorité aux actions du joueur : un geste cède immédiatement.

## 5. Ordre de prototype recommandé

1. Locomotion, caméra, AnimationTree (T-pose, root motion).
2. Une arme blanche : attaque, parade, réaction.
3. Cheval : locomotion montée, puis attaque montée.
4. Arc et piège (chasse).
5. Conduite (raycast et assists).
6. Gestuelle de conversation (additive).

Chaque étape passe par une mesure de fluidité (voir `conception/MINIJEUX-analyse-fluidite.md`)
et par le budget de l'ADR-0001 : 16,67 ms par image à 60 FPS, repli à 33,33 ms.
