# Où en est le moteur

État relevé sur `feature/char001-sprites-committed`, au commit de ce document. Les
chiffres sont mesurés, pas estimés : ils viennent de `dotnet test` et de `wc -l`.

## 1. Ce qui tourne, module par module

| Module | Taille | Ce qu'il porte |
|---|---|---|
| `Libert.Core` | 800 lignes, 19 fichiers | Identifiants de contenu, entités et composants, résultats et erreurs, événements de domaine, temps simulé, contexte de thread principal |
| `Libert.Simulation` | 3 104 lignes, 40 fichiers | Horloge, boucle, ordonnanceur, sessions (ouverture, arrêt, ticks, sauvegardes), aléatoire reproductible, store d'entités et sa capture |
| `Libert.AI` | 1 003 lignes, 10 fichiers | Besoins, santé, errance, vieillissement, météo, incidents, intérêt et chargement à la demande |
| `Libert.Characters` | 2 546 lignes, 41 fichiers | Identité, attributs vitaux, apparence, compétences, personnalité, lignée, familles, histoires de vie, métiers, recherche par nom |
| `Libert.World` | 800 lignes, 13 fichiers | Positions abstraites, zones hiérarchisées, collisions, recherche par nom |
| `Libert.Economy` | 313 lignes, 4 fichiers | Stocks et échanges |
| `Libert.Content` | 1 373 lignes, 8 fichiers | Document de contenu versionné, catalogue et ses refus, éditeur, brouillon, vocabulaire français |
| `Libert.Persistence` | 564 lignes, 4 fichiers | SQLite : schéma et migrations, sauvegardes, rétention |
| `Libert.Composition` | 722 lignes, 5 fichiers | Le lien entre simulation et disque : codecs, payload de capture, écrivain, lecteur, décision de reprise |
| `godot/` (hôte) | 2 900 lignes, 18 fichiers | Scène, HUD, carte, salle 3D, déplacement, apparence, éditeur de contenu, sauvegardes, reprise, hooks de test |
| `tools/ContentEditor.Cli` | CLI | `validate`, `list`, `show`, `set-param`, `add-entry`, `remove-entry`, `set-date`, `repair` |
| `tools/HookCampaign` | outil | lance les sept hooks du jeu sans fenêtre et rend un seul verdict, testé par un faux lanceur |

## 2. Ce qui est prouvé, et comment

1045 tests, tous verts en Release et en Debug, répartis ainsi :

| Suite | Tests |
|---|---|
| `Libert.Simulation.Tests` | 263 |
| `Libert.Content.Tests` | 169 |
| `Libert.Robustness.Tests` | 140 |
| `Libert.Characters.Tests` | 128 |
| `Libert.Persistence.Tests` | 73 |
| `Libert.Core.Tests` | 75 |
| `Libert.Composition.Tests` | 60 |
| `Libert.AI.Tests` | 49 |
| `Libert.World.Tests` | 64 |
| `Libert.Economy.Tests` | 16 |
| `Libert.HookCampaign.Tests` | 8 |

Trois campagnes adverses ont laissé des garanties écrites dans ARCH-007 : refus de
sauvegarde et de restauration (une restauration refusée ne laisse rien à moitié),
arrêt brutal (base coupée, supprimée, remplacée par un dossier), rétention (une
décisive survit à tout, l'ordre d'écriture décide et pas l'horloge).

## 3. Ce qui n'est pas prouvé, et pourquoi

- **Tout ce qui demande une fenêtre** : rendu de la carte, de la salle 3D, du panneau
  de contenu, placement du personnage et de la pierre après une reprise. Il n'y a pas
  de Godot dans le bac à sable. Ces chemins ne sont vérifiés que par le compilateur et
  par les tests moteur ; c'est exactement ce que couvre
  `docs/verification-windows.md`.
- **La reprise sur une vraie partie** : décidée, branchée, et prouvable par
  `--resume-test`, mais jamais exécutée contre un vrai moteur ici.
- **Les performances** : mesurées dans ARCH-007 sur ce bac à sable uniquement.

## 4. Dettes et limites connues, dites au lieu d'être cachées

| Sujet | État |
|---|---|
| Fichiers au-dessus de 300 lignes | `Main.Bootstrap.cs` 498, `ContentEditorPanel.cs` 474, `SqliteSessionSnapshotStore.cs` 460, `Main.cs` 441, `ContentEditor.cs` 437, `WorkshopAppearance.cs` 385, `ContentEditorPanel.Create.cs` 374, `ContentCatalog.cs` 361, `SessionCapturePayload.cs` 345, `BackgroundTaskProbe.cs` 344. Aucun au-dessus de 500, ce qui reste la règle. |
| La sauvegarde ne dit pas quel personnage est le joueur | La reprise le retrouve par son nom, et refuse si deux personnages le portent. Documenté dans ARCH-004, avec la raison de ne pas avoir touché au format. |
| Une sauvegarde lisible sans joueur arrête le démarrage | Message qui dit de relancer avec `--new-game`. Assumé : reconstruire une partie neuve par-dessus une restauration entamée demanderait de remplacer store et systèmes en cours de démarrage. |
| `--resume-test` n'écrit plus dans la base du joueur | Corrigé : `SessionCoordinator.CaptureNow` prend une capture sans écrire, et le hook la dépose dans sa propre base, effacée à chaque essai. |
| Plusieurs emplacements de sauvegarde | Hors périmètre, ARCH-004 §8. |
| La touche de sauvegarde manuelle et l'état de la dernière sauvegarde dans le HUD | Faits : `F5` sauvegarde à la demande, le statut dit quand la dernière a eu lieu et si elle a réussi. `S` n'a pas été retenue, elle fait déjà descendre le joueur. |

## 5. Où en est la feuille de route

- Phases 0 à 4 : faites.
- Phase 5 : l'éditeur de contenu est fait (bibliothèque, CLI, panneau en jeu) ; les
  sauvegardes ont gagné la cadence, la fermeture et la reprise ; restent les systèmes
  sociaux avancés, les univers supplémentaires, et la restauration partielle par
  zones.
- Avant la fusion vers `main` : la validation Windows (`build`, `test`, jeu, panneau
  photographié) et la fusion elle-même, que tu valides.

## 5 bis. L'ordre des chantiers, argumenté

Cinq chantiers restent ouverts. L'ordre proposé, avec ce qui le justifie et ce qu'il
coûte.

**1. Le monde vivant (le moins cher, le plus révélateur).** Tout est là pour que le jeu
tourne seul : besoins, santé, vieillissement, climat, incidents, métiers, stocks,
familles, sauvegardes. Personne ne l'a laissé tourner mille ticks. Les défauts qui
coûtent cher ne se voient pas en dix secondes : une santé qui passe sous zéro, un
stock qui vide une réserve, une famille qui double à chaque saison, un aléatoire qui
dérive, une sauvegarde qui grossit sans fin. Coût : un hook de longue course et des
invariants vérifiés en chemin, pas de contenu neuf. Ce que ça rapporte : la confiance
que le socle tient, avant d'empiler un monde plus riche dessus.

**2. Le modèle du monde (le plus gros, celui qui débloque le jeu).** Aujourd'hui la
carte est deux zones et une pierre posée à (30, 30) : le monde ne contient rien à
trouver. Terrains, ressources et zones multi-échelles demandent une décision de
modèle (le terrain appartient-il à la case, à la zone, ou à une entité ressource ?) et
une extension du document de contenu. C'est le chantier qui transforme un prototype en
jeu, et celui qui rend les métiers et l'économie réels au lieu d'être des nombres.

**3. Les systèmes sociaux avancés.** Ils n'ont de sens qu'une fois qu'il y a des
ressources à se disputer et des lieux à occuper : familles élargies, alliances,
conflits, autorité. Les poser avant le monde donnerait des règles sans sol.

**4. Un deuxième univers.** Il éprouve le système de contenus sur autre chose que la
préhistoire, et il est bien plus convaincant quand le monde (2) et les systèmes (3)
existent : un univers n'est intéressant que s'il a quelque chose à contenir.

**5. La restauration partielle par zones.** Elle attend les régions multi-zones du
chantier 2 : restaurer par morceau suppose qu'il y ait des morceaux.

Avant tout cela, un point d'arrêt : la fusion vers `main`, quand la validation Windows
sera passée. Ce n'est pas un chantier, c'est une porte.

## 6. La chasse aux bugs, première passe## 6. La chasse aux bugs, première passe

Trois choses trouvées en relisant ce qui vient d'être écrit, toutes corrigées :

1. **Continuations hors du thread du moteur.** Le jeu attend des tâches terminées par
   des threads du pool (une sauvegarde écrite en arrière-plan, l'ouverture de la
   session). Sous Godot, sans contexte de synchronisation installé, ces continuations
   reprennent sur le thread du pool, et le premier appel qui touche la scène est une
   violation que le moteur signale par « caller thread can't call this function in
   this node ». Corrigé : `MainThreadContext` (dans `Libert.Core`, testé) est installé
   avant le premier `await` et pompé à chaque image.
2. **La fermeture de fenêtre n'attendait pas la sauvegarde.** Godot accepte la
   demande de fermeture par défaut et quitte : la sauvegarde de fermeture courait
   contre la fin du processus. Corrigé : `AutoAcceptQuit = false`, la sauvegarde
   donneuse d'ordre au bout de quelques secondes, donc la fenêtre se ferme toujours.
3. **Duplication du chemin de lecture.** `SqliteSessionLoader` (SES-015) savait déjà
   transformer une sauvegarde en capture, avec ses refus. La décision de reprise
   refaisait ce chemin ; elle passe maintenant par le loader, un seul endroit décide
   ce qu'une sauvegarde lisible est.

Deuxième passe faite sur les transitions de la session sous charge : neuf attaques
(pause demandée deux fois dans le même tick, pause dans un tick qui échoue, arrêt
pendant une sauvegarde en cours, sauvegarde qui échoue pendant qu'un arrêt
l'attend, arrêt demandé deux fois, sauvegarde après l'arrêt, pause et sauvegarde
dans le même tick, sauvegarde annulée pendant un arrêt, temps en attente conservé
à travers une pause). Aucune faille : le moteur tient.

Troisième passe faite sur les frontières du déplacement, et deux défauts trouvés :

4. **Un pas de plusieurs cases après une image lente.** Le déplacement accumulait une
   fraction et tronquait : sur une image à 0,5 s, l'arrivée calculée était à trois
   cases, et les cases intermédiaires n'étaient jamais testées. Un joueur traversait
   l'eau. Corrigé : `Steps.OneStepTowards` ne fait avancer que d'une case par image,
   la fraction étant dépensée au même rythme.
5. **Le passage en diagonale entre deux cases bloquées.** Seule la case d'arrivée
   était testée, alors que la règle dit que le personnage n'occupe jamais aucune
   part d'une case interdite. Corrigé : `Steps.IsAllowed`, dans `Libert.World` et donc
   testé, refuse un pas de plus d'une case, un pas sur place, une arrivée bloquée, et
   une diagonale dont l'une des deux cases frôlées est bloquée.

Le hook `--collision-test` a été relu pour cette règle : il place déjà le joueur en
case adjacente avant chaque pas, donc il prouve toujours ce qu'il annonce.

Quatrième passe faite sur les hooks de test et la sortie de la salle 3D :

6. **La sortie de la salle 3D écrivait la position réconciliée sans vérifier la
   collision.** Ça passe aujourd'hui parce que la salle est plus petite que le camp,
   et c'est exactement pourquoi la vérification devait y être : une salle plus large
   ferait revenir le joueur dans un mur sans rien dire. Corrigé : `Steps.IsCellFree`,
   la même règle que le pas sans la question de l'adjacence, et la position 2D est
   conservée quand la case rendue est occupée.

7. **Les hooks annonçaient leurs preuves sans les vérifier.** Un hook cassé écrivait
   exactement la même chose qu'un hook qui marche. `HookReport` (dans `Libert.Core`,
   testé) transforme chaque attente en oui ou non, et `--collision-test` comme
   `--resume-test` sortent maintenant avec le code 0 ou 1 selon le résultat. Les
   autres hooks ont été passés au même rapport dans la passe suivante : transition,
   apparence, économie, événements, éditeur, activité et sprites rendent maintenant un
   verdict, et un échec fait sortir le processus en 1. Seul `--task-test` écrit encore
   son verdict dans le journal, parce que sa sonde n'expose pas de résultat.

8. **Sept preuves, aucune commande qui les lance ensemble.** `tools/HookCampaign` les
   enchaîne sans fenêtre, refuse un nom de hook inconnu, montre les dernières lignes de
   celui qui cède, et rend un seul code de sortie. Il est testé par un faux lanceur :
   un échec, un dépassement de délai et un nom inconnu ont chacun leur test.
