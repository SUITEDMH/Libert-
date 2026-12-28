# Où en est le moteur

État relevé sur l’arbre fusionné, avant promotion vers `main`. Les chiffres sont
mesurés, pas estimés : ils viennent de `dotnet test` et de `wc -l`.

## 1. Ce qui tourne, module par module

| Module | Taille | Ce qu'il porte |
|---|---|---|
| `Libert.Core` | 956 lignes, 21 fichiers | Identifiants de contenu, entités et composants, résultats et erreurs, événements de domaine, temps simulé, contexte de thread principal |
| `Libert.Simulation` | 3 468 lignes, 41 fichiers | Horloge, boucle, ordonnanceur, sessions (ouverture, arrêt, ticks, sauvegardes), aléatoire reproductible, store d'entités, capture et restauration sélective |
| `Libert.AI` | 1 014 lignes, 10 fichiers | Besoins, santé, errance, vieillissement, météo, incidents, intérêt et chargement à la demande |
| `Libert.Characters` | 2 546 lignes, 41 fichiers | Identité, attributs vitaux, apparence, compétences, personnalité, lignée, familles, histoires de vie, métiers, recherche par nom |
| `Libert.World` | 2 032 lignes, 28 fichiers | Positions abstraites, échelles exactes, zones hiérarchisées, régions logiques, collisions et codecs |
| `Libert.Economy` | 559 lignes, 8 fichiers | Stocks, échanges, gisements à récolter et repousse |
| `Libert.Content` | 2 164 lignes, 15 fichiers | Document de contenu versionné, bloc `world` optionnel, catalogue et ses refus, éditeur, vocabulaire français |
| `Libert.Persistence` | 564 lignes, 4 fichiers | SQLite : schéma et migrations, sauvegardes, rétention |
| `Libert.Composition` | 1 791 lignes, 8 fichiers | Le lien entre simulation et disque : codecs, payload de capture, matérialisation du monde, restauration partielle des régions, création neuve transactionnelle, écrivain, lecteur, décision de reprise |
| `godot/` (hôte) | 6 788 lignes, 27 fichiers | Scène, HUD, carte et gisements, salle 3D, déplacement, apparence et sprites, éditeur de contenu, sauvegardes, reprise complète et preuve de restauration partielle, hooks de test |
| `tools/ContentEditor.Cli` | CLI | `validate`, `list`, `show`, `set-param`, `add-entry`, `remove-entry`, `set-date`, `repair` |
| `tools/HookCampaign` | outil | lance les huit hooks du jeu sans fenêtre et rend un seul verdict, testé par un faux lanceur |

## 2. Ce qui est prouvé, et comment

1 200 tests, tous verts en Release et en Debug, répartis ainsi :

| Suite | Tests |
|---|---|
| `Libert.Simulation.Tests` | 266 |
| `Libert.Content.Tests` | 196 |
| `Libert.Robustness.Tests` | 143 |
| `Libert.Characters.Tests` | 128 |
| `Libert.Persistence.Tests` | 73 |
| `Libert.Core.Tests` | 75 |
| `Libert.Composition.Tests` | 91 |
| `Libert.AI.Tests` | 51 |
| `Libert.World.Tests` | 126 |
| `Libert.Economy.Tests` | 43 |
| `Libert.HookCampaign.Tests` | 8 |

La campagne Godot Linux est aussi verte (**8/8 hooks**) : `--resume-test` et
`--carried-resume-test` vérifient en plus la restauration partielle dans un store hôte
isolé, sans écrire dans la sauvegarde du joueur. La création d’un monde neuf avec le
bloc `world` utilise `WorldContentRegionLoader.MaterializeFresh` ; les tests neufs
couvrent plusieurs régions, la conservation d’une entité localisée et un refus sans
mutation du store réel. Le rollback d’insertion reste couvert par les tests du socle.

Trois campagnes adverses ont laissé des garanties écrites dans ARCH-007 : refus de
sauvegarde et de restauration (une restauration refusée ne laisse rien à moitié),
arrêt brutal (base coupée, supprimée, remplacée par un dossier), rétention (une
décisive survit à tout, l'ordre d'écriture décide et pas l'horloge).

## 3. Ce qui n'est pas prouvé, et pourquoi

- **Le rendu sous Windows** : les hooks et les captures ont été exécutés sous Linux
  avec `xvfb`, mais la fenêtre, le rendu et le panneau restent à valider sous Windows.
  La checklist est `docs/verification-windows.md`.
- **La reprise sur une vraie partie Windows** : la chaîne SQLite legacy est testée
  sous Linux (capture sans `contentVersions`, restauration avec `ai.health`, nouvelle
  sauvegarde contenant ce système). La reprise de ta base Windows et le rendu restent
  à valider sur ton PC.
- **Les performances** : mesurées dans ARCH-007 sur ce bac à sable uniquement.

## 4. Dettes et limites connues, dites au lieu d'être cachées

| Sujet | État |
|---|---|
| Fichiers au-dessus de 300 lignes | `Main.World.cs` 568, `Main.Bootstrap.cs` 556, `Main.cs` 522, `ContentCatalog.cs` 535, `ContentEditorPanel.cs` 474, `ContentEditor.cs` 462, `SqliteSessionSnapshotStore.cs` 460, `SessionCapturePayload.cs` 406, `WorkshopAppearance.cs` 385, `WorldContentFactory.cs` 387, `ContentEditorPanel.Create.cs` 374, `BackgroundTaskProbe.cs` 344, `WanderSystem.cs` 330, `Main.SelfTests.cs` 330, `EntityStoreSystem.cs` 463, `WorldRegionRestore.cs` 442, `WorkshopSpriteSet.cs` 310 et `Main.ResumeTest.cs` 319. Quatre fichiers dépassent 500 lignes ; leur réduction reste à faire. |
| La sauvegarde ne dit pas quel personnage est le joueur | La reprise le retrouve par son nom, et refuse si deux personnages le portent. Documenté dans ARCH-004, avec la raison de ne pas avoir touché au format. |
| Une sauvegarde lisible sans joueur arrête le démarrage | Message qui dit de relancer avec `--new-game`. Assumé : reconstruire une partie neuve par-dessus une restauration entamée demanderait de remplacer store et systèmes en cours de démarrage. |
| `--resume-test` n'écrit plus dans la base du joueur | Corrigé : `SessionCoordinator.CaptureNow` prend une capture sans écrire, et le hook la dépose dans sa propre base, effacée à chaque essai. |
| Plusieurs emplacements de sauvegarde | Hors périmètre, ARCH-004 §8. |
| La touche de sauvegarde manuelle et l'état de la dernière sauvegarde dans le HUD | Faits : `F5` sauvegarde à la demande, le statut dit quand la dernière a eu lieu et si elle a réussi. `S` n'a pas été retenue, elle fait déjà descendre le joueur. |

## 5. Où en est la feuille de route

- Phases 0 à 4 et 4 bis : faites.
- Phase 5 : l'éditeur de contenu est fait (bibliothèque, CLI, panneau en jeu) ; les
  sauvegardes ont gagné la cadence, la fermeture et la reprise. Le socle multi-échelles,
  les régions et le bloc `world` sont implémentés ; le socle de restauration partielle
  par région est implémenté (ARCH-009), avec une preuve branchée dans `--resume-test`
  et un chargement automatique dans la création d’un monde neuf Godot. Restent les
  systèmes sociaux avancés, les univers supplémentaires et le chargement dynamique
  des zones selon la position.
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

**2. Le modèle du monde, suite.** Les terrains par zone, les gisements à récolter et
leur repousse sont en place. Les échelles exactes, les régions, le bloc `world` et leur
branchement sur l'hôte sont maintenant implémentés et testés. Reste à rendre le monde
plus vaste avec de nouveaux contenus. Le socle de restauration partielle par région est
fait (ARCH-009) ; la création neuve utilise maintenant la restauration par région,
et le chargement et le déchargement dynamiques restent séparés.

**3. Les systèmes sociaux avancés.** Ils n'ont de sens qu'une fois qu'il y a des
ressources à se disputer et des lieux à occuper : familles élargies, alliances,
conflits, autorité. Les poser avant le monde donnerait des règles sans sol.

**4. Un deuxième univers.** Il éprouve le système de contenus sur autre chose que la
préhistoire, et il est bien plus convaincant quand le monde (2) et les systèmes (3)
existent : un univers n'est intéressant que s'il a quelque chose à contenir.

**5. Le chargement dynamique des zones.** Le socle de restauration partielle par région
est implémenté et testé (ARCH-009) : une région, sa fermeture de dépendances, la réutilisation
des entités identiques et le rollback sont définis. La preuve hôte et la création neuve
sont branchées ; restent à découper la capture, à charger/décharger les zones selon la
position du joueur et à trancher le gel des zones éloignées.

Avant tout cela, un point d'arrêt : la fusion vers `main`, quand la validation Windows
sera passée. Ce n'est pas un chantier, c'est une porte.

## 6. La chasse aux bugs, première passe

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

Cinquième passe faite sur la reprise réelle :

8. **Le climat était créé avant la restauration.** Le store n'était donc pas vide et
   `entity.restore_invalid_state` bloquait le démarrage réel. La création est désormais
   réservée à une partie neuve, dans `Main.World.cs`, et la reprise retrouve l'unique
   climat restauré.
9. **L'apparence par défaut était réappliquée après une reprise.** L'avatar restauré est
   maintenant construit depuis les caractéristiques de la sauvegarde. Le hook
   `--resume-test` compare aussi toutes ces caractéristiques avant et après la reprise.

Sixième passe faite sur la campagne de hooks :

10. **Sept preuves, aucune commande qui les lance ensemble.** `tools/HookCampaign` les
    enchaîne sans fenêtre, refuse un nom de hook inconnu, montre les dernières lignes de
    celui qui cède, et rend un seul code de sortie. Il est testé par un faux lanceur :
    un échec, un dépassement de délai et un nom inconnu ont chacun leur test.

Septième passe de chasse aux bugs, sur les reproductions externes :

- Le focus de l’errance est maintenant fourni dynamiquement par l’hôte : il suit le
  joueur créé ou restauré au lieu de conserver un identifiant vide à la composition.
- `SpawnBush` ne laisse plus d’entité fruit vide et estampille chaque vrai nœud avec
  `DefinitionVersions[fruit]`, pas avec la version du document.
- L’auto-récolte est refusée (`economy.self_harvest`) sans supprimer le nœud ni créditer
  un stock inexistant. Un porteur de pierre supprimé est traité comme une pierre au sol,
  ce qui permet de la ramasser ou de la déposer sans rester bloqué.
- Les différences de coordonnées sont calculées en `Int128` et le sens d’un pas par
  comparaisons : les sauts extrèmes sont refusés et `OneStepTowards` ne déborde plus.
- Les captures refusent les propriétés JSON dupliquées et les champs `randomness`
  inconnus. Un `LastCompletedTickIndex` à `long.MaxValue` est refusé avant l’initialisation,
  à l’écriture SQLite et dans le parser, au lieu de produire une exception tardive.
- Le couplage besoins → santé était testé mais absent de la composition Godot :
  `ai.health` est maintenant déclaré dans la préhistoire et enregistré par
  `BuildScheduler`, après sa dépendance `ai.needs`. Les proofs Godot de reprise et de
  reprise portée confirment le démarrage avec ce système.

Une longue course de 1 000 ticks sur les besoins, la santé et l’errance, avec quatre
sauvegardes/reprises, compare un monde continu à un monde restauré : trajectoires,
état et captures restent identiques. Un second scénario de 1 000 ticks couvre la
repousse (`world.regrowth`) : la quantité reste bornée à sa capacité et les captures
et restaurations répétées restent identiques. Le hook de reprise compare aussi les
régions, les scales, les positions monde et `contentVersions`. La solution passe
**1 200 tests en Debug et en Release** ; les builds Godot Debug et Release sont à zéro
avertissement et zéro erreur, et la campagne de hooks est verte. La validation Windows
et la CI distante restent à faire.
