# Analyses de fluidité des mini-jeux du premier lot

**Version :** 1.0\
**Statut :** Proposé, non validé humainement\
**Date :** 2027-01-02\
**Dépendances :** ADR-0012, ADR-0001 (P2 : 60 FPS, repli 30 FPS)\
**Document parent :** ADR-0012 : mini-jeux, moteur générique

Définition retenue : la fluidité, c'est la continuité entre l'intention du joueur et le résultat
affiché, sans à-coup perceptible, sans atténuation et sans modification de l'état du monde.
Référence catalogue : « Préparation → Exécution → Diagnostic → Résultat », « un mini-jeu doit
récompenser la compétence et le jugement, pas seulement la vitesse ».

## 1. Critères mesurables

| Critère | Cible | Mesure |
|---|---|---|
| Latence entrée→réaction | ≤ 1 frame (16 ms) | la jauge lit l'entrée dans `_Input`/`_Process`, pas dans une coroutine |
| Temps de transition de phase | ≤ 0,15 s | crossfade/affichage immédiat, pas de chargement |
| Continuité du temps | le temps du mini-jeu rejoint le temps du monde | `r.Temps` répercuté |
| Courbe de difficulté | 60–70 % de réussite en fin d'apprentissage | seuils et vitesses par étape |
| Accessibilité | 3 entrées possibles, vitesse/cible réglables | `Espace/Entrée/clic`, `vitesse`, `largeur`, `tolerance` |

## 2. Analyse par mini-jeu

### 2.1 Fabrication (moteur séquentiel générique)
- **Contrôles** : clic/bouton pour la préparation ; Espace/clic pour les jauges ; 4 boutons pour
  les séquences. Une seule action dominante à la fois → pas de conflit de touches.
- **Ressenti** : la préparation est rapide (3 actions), l'exécution enchaîne des gestes courts,
  le diagnostic clos par un choix. Le rythme « préparatoire → geste → jugement » colle au métier.
- **Fluidité** : les jauges oscillent en boucle et répondent à la validation dès la frame d'entrée.
  Les séquences affichent l'élément courant (curseur doré) pour guider le regard.
- **Risque** : une séquence trop longue casse le rythme. Cible : 4–6 gestes.
- **Accessibilité** : remplacer la jauge par un choix (type `diagnostic`) si les réflexes sont un
  obstacle ; élargir `largeur`/`tolerance`.

### 2.2 Pêche
- **Contrôles** : viser (jauge), lancer (jauge), tension (maintenir/relâcher).
- **Ressenti** : trois temps forts distincts (observation, lancer, combat avec le poisson) -
  c'est le mini-jeu le plus « physique » du lot.
- **Fluidité** : la tension est continue (la ligne dérive, le joueur corrige en temps réel) ;
  c'est le meilleur vecteur de sensation. La dérive aléatoire (_sensDerive) évite la monotonie.
- **Risque** : une fenêtre de 8 s peut longue ; la barre de progression sous la jauge donne le temps
  restant, ce qui évite l'impression d'attente.
- **Accessibilité** : la tension peut être jouée au clic comme au clavier ; réduire `duree` et
  élargir `largeur` pour une version facile.

### 2.3 Soins (diagnostic abstrait)
- **Contrôles** : lecture, cases à cocher, validations. Aucun défi de réflexe.
- **Ressenti** : réflexion, hiérarchisation, jamais de la vitesse. Le budget d'examens crée une
  tension douce.
- **Fluidité** : transitions immédiates entre les panneaux ; le compteur de budget est visible en
  permanence (pas de désagrément de type « clics gaspillés »).
- **Risque** : l'étape « observation » peut paraître passive. Elle est volontairement courte et
  suivie d'un bouton d'action.
- **Accessibilité** : excellente par nature (texte + choix). Ajouter des sous-titres/contraste.

## 3. Transverse : framework

- Le HUD affiche le **nom, la phase et le minuteur** en permanence : le joueur sait toujours où
  il en est (continuité informationnelle).
- Le résultat est affiché 2,5 s avant de rendre la main, puis le monde reprend : transition
  explicite, pas de coupure sèche.
- Les scores d'étape apparaissent dans le HUD (feedback immédiat) sans interrompre le jeu.

## 4. Comparatif rapide des trois mini-jeux

| | Fabrication | Pêche | Soins |
|---|---|---|---|
| Domaine | précision + mémoire | précision + tension | raisonnement |
| Pression temporelle | moyenne | forte (tension) | faible |
| Courbe | paliers | 3 actes | 4 paliers |
| Accessibilité native | bonne | moyenne | excellente |
| Risque de frustration | séquence longue | tension trop dure | lecture dense |

## 5. Prochaines analyses de fluidité (quand le 3D arrive)

- Locomotion ↔ caméra ↔ AnimationTree (blend 0,15–0,25 s, root motion).
- Attaque : fenêtre d'entrée, hitstop, retour à la locomotion.
- Conduite : transfert de charge, ABS, contre-brassage : voir `02_Comparatifs_techniques.md`.
