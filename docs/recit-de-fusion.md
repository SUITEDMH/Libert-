# Récit de fusion vers `main`

À coller tel quel quand la validation Windows est passée. Il décrit ce que la branche
apporte, ce qui est prouvé, et ce qui reste à regarder de tes yeux.

## Ce que la branche apporte

**Sauvegardes et reprise.** Le jeu sauvegarde de lui-même toutes les vingt secondes de
temps de jeu, cinq sauvegardes automatiques gardées, et sauvegarde à la fermeture de la
fenêtre avant de quitter. Au démarrage, il reprend la dernière : la session est rouverte
sur sa capture, le monde n'est pas recréé, il est relu (joueur, camp, PNJ, pierre là où
elle a été laissée, horloge, météo). `--new-game` repart de zéro sans effacer le fichier,
`--no-saves` désactive l'écriture, `F5` sauvegarde à la demande, et le statut dit quand et
si la dernière sauvegarde a réussi.

**Éditeur de contenu utilisable sans lire de code.** Panneau en jeu (`C`) en français :
noms d'éléments et de réglages, unités et bornes affichées, curseurs de couleur avec
aperçu, recherche insensible aux accents, filtre par catégorie, tri par catégorie puis
nom avec le nombre de réglages, refus en phrases avec la ligne technique en dessous,
créer et dupliquer depuis un nom, supprimer avec confirmation et avec la liste de qui
utilise encore l'élément, préparer la date du fichier, réparer un document refusé. La CLI
parle la même langue.

**Le moteur, durci.** Trois campagnes adverses (refus de sauvegarde et de restauration,
arrêt brutal, rétention) et deux chasses aux bugs ont trouvé et corrigé : une
restauration refusée qui laissait une entité derrière elle, un contexte de thread absent
qui faisait reprendre les continuations hors du thread du moteur, une fermeture de fenêtre
qui n'attendait pas sa sauvegarde, un chemin de lecture dupliqué, un pas de plusieurs
cases après une image lente, et un passage en diagonale entre deux cases bloquées.

**Découpages.** Plus aucun fichier au-dessus de 500 lignes : le plus gros est à 498.

## Ce qui est prouvé

1033 tests verts en Release et en Debug, sur 10 suites. Les garanties des campagnes
adverses sont listées dans ARCH-007 avec les tests qui les portent. Le câblage des
sauvegardes et de la reprise est décrit dans ARCH-004.

## Ce qui reste à vérifier chez toi

`docs/verification-windows.md` : le build et les tests sous Windows, le jeu qui sauvegarde
et reprend, `--resume-test` qui compare la position, les besoins, l'horloge et les PNJ
avant et après restauration, `--new-game`, `--no-saves`, l'éditeur pas à pas, et le PNG du
panneau pour la mise en page.

## Ce que la fusion ne règle pas

- La sauvegarde ne dit pas quel personnage est le joueur : la reprise le retrouve par son
  nom et refuse si deux le portent (ARCH-004).
- Une sauvegarde lisible mais sans joueur arrête le démarrage avec un message qui dit de
  relancer avec `--new-game`.
- Les emplacements de sauvegarde multiples restent hors périmètre (ARCH-004 §8).
- Le socle de restauration partielle par région est implémenté (ARCH-009) ; le chargement
  dynamique des zones et le monde vivant restent des chantiers de la phase 5.
