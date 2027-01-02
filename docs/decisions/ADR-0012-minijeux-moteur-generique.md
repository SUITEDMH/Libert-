# ADR-0012 : Mini-jeux d'activités, moteur générique et règles pures

**Statut :** Proposé, non validé humainement. Les décisions ci-dessous ne prennent effet qu'après
validation par le responsable humain du système concerné (CONTRIBUTING, étape 6).\
**Date :** 2027-01-02\
**Périmètre :** mini-jeux 2D du premier lot (10 fiches jouables), format des fiches, séparation
règles et rendu, gel du monde pendant une activité. Hors périmètre : activités 3D (voir
`docs/architecture/MINIJEUX-plan-3d.md`), intégration au catalogue de contenus partagé et
au gameplay.

## Contexte

Le cahier des charges du kit (hors dépôt) décrit douze mini-jeux et une architecture
commune : préparation, exécution, diagnostic, résultat, variantes, accessibilité. Le premier
lot doit prouver que ces activités sont jouables, testables et intégrables dans l'hôte
existant, sans figer une mécanique par métier.

## Décisions

### D1. Version de la pile

La pile suit ADR-0001 P4 : **Godot 4.8 .NET** et **.NET 10**. Le premier lot avait été
préparé sur Godot 4.4 et .NET 8 ; le responsable du projet a choisi l'alignement sur le
dépôt le 2027-01-02. Le code reste écrit en syntaxe compatible C# 10.

### D2. Règles pures, rendu séparé

Les règles vivent dans `src/Libert.MiniJeux`, une bibliothèque sans Godot. Elles sont
testées par xUnit. L'écran (`godot/MiniJeux`) lit l'état du moteur et ne décide rien.

Conséquence : un changement de règle se teste sans lancer Godot, et le moteur peut servir à
d'autres contextes (PNJ automatisés, simulation) sans dépendance graphique.

### D3. Moteur générique par types d'étapes

Une fiche décrit une suite d'étapes. Six types sont reconnus : `preparation`, `precision`,
`sequence`, `observation` (modes `lecture`, `reaction`, `tension`), `diagnostic` et
`examens`. Un type inconnu est refusé.

Les dix fiches 2D utilisent ce moteur sans code C# propre. Le contenu, pas le code, porte la
variation entre métiers (principe 4 du projet).

### D4. Contenu versionné, lecteur strict

Chaque fiche porte `version` (entier, 1 aujourd'hui) et `date` (AAAA-MM-JJ), en cohérence avec
la section « Versionnement des contenus de jeu » de `docs/README.md`.

Le lecteur :

- refuse une version supérieure à celle qu'il connaît ;
- refuse tout champ inconnu, à la racine comme dans une étape ;
- refuse les incohérences (bonne réponse absente des options, budget supérieur au nombre
  d'examens, direction inconnue dans une séquence, identifiant en double) ;
- ne corrige jamais un contenu en silence.

Les fiches vivent dans `godot/content/minijeux/`, hors du catalogue partagé (`src/Libert.Content`). Ce catalogue n'est pas modifié par ce lot : l'ajout d'une
catégorie `minijeu` au catalogue partagé est une modification transversale, à soumettre à
l'architecte logiciel principal.

### D5. Déterminisme

Toute la part aléatoire (signal de réaction, dérive de la tension) passe par un
`System.Random` fourni par l'appelant. Une même graine et les mêmes entrées donnent le même
résultat, ce qui permet les tests, les rejeux et, plus tard, la reprise exacte.

### D6. Récompenses

Les récompenses dérivent de la qualité (moyenne des scores d'étapes, sur 100) et du seuil de
réussite de la fiche :

- `fatigue` : valeur fixe ;
- `reputation` : valeur, multipliée par 0,4 en cas d'échec ;
- `revenus` et autres compétences : valeur multipliée par la qualité (0 à 1,5) ;
- `produit` : livré seulement en cas de réussite.

Le monde applique ce résultat. Le framework n'écrit pas dans la sauvegarde.

### D7. Gel du monde pendant une activité

Pendant que l'écran est ouvert (F9), l'hôte suspend la simulation et les déplacements, selon le
modèle déjà utilisé par le panneau des mondes (F8). Un mini-jeu ne doit pas laisser le temps
du monde s'écouler sans le joueur.

### D8. Pas de scène intime, pas de contenu sensible

Les fiches ne contiennent aucune scène intime. La drague et le rendez-vous restent au niveau
du choix social. La règle de contenu applicable aux mineurs doit être confirmée par le responsable
de contenu avant toute fiche de ce type.

## Conséquences

- 41 tests unitaires et la vérification headless couvrent les règles et le chargement réel.
- Deux activités (conduite, exploration) restent en attente : elles dépendent du plan 3D et ne
  figurent dans le dépôt que comme fiches non jouables, avec leur raison.
- Le gameplay n'appelle pas encore l'écran : le lien avec les métiers, les PNJ et la
  sauvegarde est une étape suivante.
- Les textes de jeu sont provisoires et attendent une relecture du responsable de contenu.

## Limites connues

- Le rendu n'a pas été observé visuellement (aucun écran dans l'environnement de
  vérification). La vérification porte sur le moteur, le chargement des fiches et le parcours
  d'ouverture et de fermeture.
- Les boutons et la mise en page sont simples ; l'accessibilité complète (manette, tactile,
  réglage de vitesse) reste à faire.
- L'export Android n'a pas été testé avec les nouvelles fiches.

## Historique

- 2027-01-02 : proposition initiale (intégration du kit de mini-jeux, alignée sur le dépôt).
