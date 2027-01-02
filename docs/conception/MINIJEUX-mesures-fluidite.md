# Mesures de fluidité des mini-jeux (moteur de règles)

**Version :** 1.0\
**Statut :** Mesures locales, non validées humainement\
**Date :** 2027-01-02\
**Dépendances :** ADR-0012, ADR-0001 (P2 : budget de 16,67 ms par image à 60 FPS)\
**Document parent :** MINIJEUX-analyse-fluidite.md

## 1. Ce qui est mesuré

Le moteur de règles `Libert.MiniJeux`, sans rendu. Le coût de l'écran Godot (dessin des
jauges, texte, boutons) n'est **pas** mesuré ici : le sandbox n'a pas d'affichage. Les chiffres
ci-dessous bornent donc seulement la part logique de chaque image.

## 2. Méthode

- Banc d'essai : console .NET 10, build Release. Il n'est pas versionné dans le dépôt
  (`/home/user/mesures_minijeux`, hors dépôt) ; il référence `src/Libert.MiniJeux` directement.
  Le versionner est possible si la revue le demande.
- Fiches : les 12 de `godot/content/minijeux/`.
- **Lecture** : moyenne de 2 000 analyses d'une fiche (JSON vers définition validée).
- **Partie** : moyenne de 300 parties complètes pilotées par le joueur scripté, graines 0 à 299.
- **Pas** : coût d'un appel `Avancer(1/60)`, moyenne sur 2 000 000 de pas (la partie est
  recommencée quand elle se termine).
- Machine : 2 cœurs, Linux, sandbox partagé. Les chiffres sont relatifs, pas des promesses.

## 3. Résultats

| Fiche | Jouable | Lecture (µs) | Partie complète (ms) | Pas à 60 FPS (ns) |
|---|---|---|---|---|
| agriculture_elevage | oui | 116,9 | 0,045 | 36 |
| commerce | oui | 42,2 | 0,008 | 25 |
| drague_rendezvous | oui | 27,5 | 0,009 | 28 |
| fabrication_artisanat | oui | 24,4 | 0,010 | 31 |
| fabrication_cuisine | oui | 33,5 | 0,014 | 29 |
| musique_danse | oui | 24,5 | 0,011 | 28 |
| peche | oui | 18,2 | 0,093 | 53 |
| rituel_magique | oui | 29,2 | 0,008 | 26 |
| soins | oui | 27,2 | 0,006 | 21 |
| sport_entrainement | oui | 34,0 | 0,018 | 43 |
| conduite_pilotage | non | 41,7 | non mesuré | non mesuré |
| exploration_3d | non | 25,0 | non mesuré | non mesuré |

## 4. Lecture des résultats

- Le pas le plus coûteux (pêche, 53 ns) représente environ **0,0003 %** du budget d'une image à
  60 FPS (16,67 ms). La logique n'est pas un facteur de fluidité.
- Une partie complète dure au plus 0,093 ms de calcul (pêche). Côté jeu, la partie avance pas
  à pas, image après image : ce total n'est pas un coût par image.
- La lecture d'une fiche (au plus 0,12 ms) n'a lieu qu'au chargement, jamais pendant une image.
- **Conclusion** : la fluidité des mini-jeux dépend entièrement du rendu de l'écran Godot et du
  nombre de nœuds dessinés. Ce coût reste à mesurer sur le matériel cible (ADR-0001 P1).

## 5. Ce qui reste à mesurer

1. Temps de `_Draw` de `MiniJeuZone` et de l'overlay, ouvert dans Godot 4.8 sur un PC modeste.
2. Coût de la création des nœuds à l'ouverture du menu (allocations, pas de ramasse-miettes).
3. Page web : temps d'une image du prototype HTML dans un navigateur (non mesuré).

## 6. Limites

- Machine de développement, non représentative du matériel cible.
- Pas de mesure du rendu, donc pas de FPS réel annoncé.
- Un seul passage de mesure : pas de distribution, pas d'écart-type.
