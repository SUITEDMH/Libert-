# Libert Host - hôte Godot minimal

Projet Godot **4.8 .NET** qui héberge le moteur Libert : une session démarre au lancement et la boucle de simulation tourne, affiché par un label (tick, horloge, besoins de l'habitant).

## Ouvrir et lancer

1. Ouvrir **Godot 4.8 .NET** (l'éditeur dont le titre mentionne .NET).
2. *Import* → sélectionner **ce dossier** (`godot/`) comme projet.
3. **F5** (Play) : le label « Libert - hôte Godot » apparaît, le tick s'incrémente (~1 par seconde), la faim de l'habitant monte.

## Première carte 2D

La fenêtre affiche les zones créées par `Libert.World` : la plaine 0..100, le camp 10..40 imbriqué, la rivière 90..96 sur 20..80, et les quatre bordures du monde. Déplacement au clavier : **ZQSD, WASD ou flèches**. Le clic de souris ne déplace pas le personnage dans cette version. Si le HUD indique `Paused`, appuie sur **Espace** pour reprendre la simulation ; E et le déplacement clavier sont actifs uniquement en `Running`. La position est stockée dans le moteur sous forme de composant `Location` et la zone courante est affichée dans le label.

Première ouverture : l'éditeur construit la solution C# automatiquement (ou `Build → Build Solution`).

### Bordures du monde

Quatre zones de collision de deux unités d'épaisseur, enfants de la plaine, ferment la carte : `bord_nord`, `bord_sud`, `bord_ouest`, `bord_est`. Elles sont créées par le moteur (`Zones.Create` avec `blocksMovement`), pas par la vue : le déplacement du joueur comme l'errance des PNJ passent par `Zones.IsBlocked` et s'arrêtent donc sur les mêmes règles. Une zone est refusée avant l'entrée, jamais après, et le personnage n'occupe aucune partie d'une case interdite.

Le contour bleu visible sur la carte est la couleur que l'hôte donne à toute zone de collision : la rivière et les bordures se lisent de la même façon. Deux unités suffisent pour que l'avatar, dessiné autour de son propre centre, reste à l'intérieur de la carte.

Dans la salle 3D, seuls les PNJ dont la position relève du camp y sont projetés : les errants de la plaine restent invisibles plutôt que d'apparaître en boîtes vertes derrière les murs. Le cube du joueur, lui, est borné aux limites du camp par `RoomView`.

## Budgets de transition et LOD

Le mode `--dynamic-world` reste opt-in. Le streamer mesure la durée de ses
transitions ; ses budgets hard sont optionnels (`DynamicRegionTransitionOptions`)
et ne sont pas activés par défaut dans l'hôte. Un report atomique conserve la
projection précédente et journalise les travaux en attente, sans modifier le tick
logique synchrone.

La vue utilise un carré de 12 px près du focus et un point de 4 px plus loin sur
la carte, y compris pour les buissons. Dans la salle, les PNJ proches restent des
cubes et les PNJ lointains des plans horizontaux. Ces choix ne changent ni les
positions ni le store ni l'archive. Le rayon de culling de présentation initial
est copié du rayon de simulation, mais reste indépendant. Le rayon de détail initial
est la moitié de ce rayon de présentation, borné à une case ; il reste à valider
visuellement.

Mesurer les transitions et les frames, sans assertion de durée dans les tests :

```bash
dotnet run --project benchmarks/Libert.Benchmarks -c Release
dotnet run --project benchmarks/Libert.Benchmarks -c Release -- --session-codecs
godot --headless --path godot -- --view-benchmark --dynamic-world --no-saves
# En mode fenêtré, le hook mesure FramePostDraw :
xvfb-run -a godot --path godot -- --view-benchmark --dynamic-world --no-saves
```

Les instantanés et la machine de calibration sont dans
`docs/decisions/ADR-0010-transition-budgets-et-lod.md`.

## Éres et gisements du monde

La préhistoire est le document par défaut. Pour choisir explicitement une autre
ère autonome :

```bash
godot --headless --path godot -- --era prehistoire --no-saves
godot --headless --path godot -- --era neolithique --new-game --no-saves
```

`godot/content/prehistoire.json` contient la forêt, sa région, trois gisements
de fruits et un gisement de silex. `godot/content/neolithique.json` déclare ses propres entrées et deux
gisements de silex. Le bloc `world.resources` porte pour chaque gisement un
identifiant stable, un item, une région, une position canonique, une quantité
initiale et une capacité ; les valeurs manquantes ou invalides sont refusées.
Les nœuds sont materialisés avec leurs définitions, puis récoltés par la touche
`E` comme les fruits. Une ère inconnue arrête le démarrage avec un code non nul.

Le bloc `world.families` déclare les familles et leurs personnages (`id`, `name`,
`role`, `position`, `walker`) ; `player_family` et `player_role` placent le joueur.
Les entités sociales sont créées par `SocialContentFactory`, avec des identifiants
stables et un rollback complet en cas de refus. Dans le HUD, **H** choisit une autre
famille, **F** forme/dissout une alliance, **G** déclare/résout un conflit et **K**
escalade le conflit. Les refus du moteur restent visibles dans le HUD et le journal.

Les sauvegardes modernes portent l'identifiant de l'ère dans
`UniverseContext` ; une reprise demandée dans une autre ère est refusée. Une
ancienne sauvegarde sans contexte reste lisible en préhistoire, mais est refusée
pour la néolithique plutôt que de supposer son contenu.

## Habillage 2D par les sprites CHAR-001

L'habitant est dessiné par empilement de couches, une par couche composée par l'atelier (corps, yeux, ocre, pagne, haut, collier, barbe, cheveux), chacune teintée par la couleur que le moteur enregistre dans `appearance.*`. L'apparence par défaut vient de `content/appearance-default.json`, passée par le pont `WorkshopAppearance` : le host ne code aucune règle de composition et n'écrit aucune couleur en dur.

Huit directions et huit images de marche, aux lignes et colonnes de la planche de l'atelier (9 colonnes de 192 px dont une pose fixe, 8 lignes).

Les sprites sources sont versionnés : ils sont produits par l'extracteur et le manifeste en porte les empreintes, contrôlées par `Char001AssetsTests`. Avant un import Godot ou un export sur une copie neuve, préparez leur copie non importée :

```bash
dotnet run --project tools/PrepareChar001Assets -c Release -- \
  --source assets/characters/CHAR-001 \
  --output godot/assets/characters/CHAR-001
```

Cette étape vérifie chaque taille et chaque SHA-256, copie le manifeste sans le modifier et écrit chaque sprite sous la forme `sprites/….webp.bin`. Le suffixe empêche Godot d'importer les WebP comme textures : `WorkshopSpriteSet` lit ensuite les octets originaux avec `Godot.FileAccess`, y compris depuis un PCK exporté. Le dossier `godot/assets/characters/CHAR-001/` est régénéré et ignoré par Git ; il ne devient pas une seconde source de vérité.

L'hôte privilégie `res://assets/characters/CHAR-001`. Pour itérer sur l'art sur le bureau, un chemin explicite reste possible avec `LIBERT_CHAR001_SPRITES`, puis les anciens dossiers du dépôt et de `Production_Artistique` servent de repli. Ces replis utilisent aussi `FileAccess`. Sans sprites lisibles, l'habitant reste le carré orange : le jeu démarre toujours, et le journal dit quel cas s'applique. Le manifeste et chaque sprite sont de nouveau contrôlés à la décodation ; un chemin absolu, une traversée ou une empreinte incorrecte est refusé.

Fidélité à l'atelier : les couches d'ombre (`ombre:`) passent sous les couches teintées à l'alpha de l'atelier (0,34). Le contour sombre de l'atelier n'est pas repris : il est obtenu en décalant la planche entière quatre fois, ce qui suppose un canevas. Un contour par shader est une décision séparée.

Les planches sont réduites à des cellules de 48 px avant l'envoi au GPU : à 192 px, douze planches décodées coûtaient environ 127 Mo de mémoire vidéo pour une figure dessinée à 23 px de haut. La réduction se fait par divisions successives, et l'avatar lit la taille de cellule dans l'image chargée plutôt que de la supposer.

## SYS-NPC et carrière — socle vertical

L'hôte enregistre `ai.npc_objectives` selon la capture et active le composant d'objectif sur les PNJ sociaux matérialisés, jamais sur le joueur. Les PNJ sociaux utilisent une horloge canonique de **60 ticks logiques par seconde** ; sur le chemin legacy, les niveaux `Detailed`, `Intermediate` et `Aggregated` correspondent à des batches de **1**, **4** et **60** ticks. La projection et le gel existants sont conservés, et les restes temporels sont persistés pour reprise sans divergence.

La mémoire est append-only et les composants `ai.npc_canonical_simulation`, `ai.npc_memory` et `character.career_progress` ont leurs codecs dans `SessionCodecs.Build()`. Les captures courantes écrivent `npcSimulationVersion = 1`; une capture legacy sans marqueur reste non marquée et n'est pas rétrofittée. Une version non positive est refusée à la sérialisation et à l'ouverture (`session.invalid_capture`).

`ContentActivityExecutor` reste opt-in. Avec le lien **`link_harvest`**, une récolte validée appelle `CareerProgression.CompleteWork` dans la même transaction atomique que la prise et le stock ; un échec de carrière annule toute la transaction.

Les gates locaux du 2026-12-30 après le durcissement des relations existantes sont **1 820/1 820 tests en Debug et Release**, builds Godot Debug/Release **0 avertissement/0 erreur** et campagne **16/16 hooks verts**. Le benchmark ciblé `--session-codecs` mesure les lectures et écritures ; les parcours de relations dirigées sont comparés avant/après dans `/tmp/libert-relations-bench-final-summary.txt`. Windows et la CI distante restent des validations distinctes.

## Limites connues

- **Export et Android :** l'APK doit être reconstruit après `PrepareChar001Assets`. Le preset `Android` inclut `assets/characters/CHAR-001/*` dans `include_filter`, car les `.json` et `.webp.bin` ne sont pas des resources importées. La validation de l'APK reste distincte du hook headless de l'éditeur.
- **Tenue du catalogue :** la touche `P` change la couleur du cube 3D, mais pas l'avatar 2D, parce que les couches de l'atelier ne portent pas la tenue du catalogue. Le journal le dit explicitement depuis le 2026-12-22.
- **Sauvegardes :** en mode non interactif, au démarrage, la dernière sauvegarde lisible du slot `default` est restaurée dans un magasin vide. Le climat n'est créé que pour une partie neuve et l'avatar restauré lit les caractéristiques de la sauvegarde, sans réappliquer l'apparence par défaut. `--new-game` ignore la sauvegarde et `--no-saves` désactive la sauvegarde.
- **Checkpoint :** **F6** demande un snapshot `Checkpoint` dans le slot Godot dédié `checkpoint`, sans remplacer la sauvegarde `default` ni changer la reprise automatique du slot `default`. **F5** ouvre la saisie du nom puis écrit une sauvegarde manuelle nommée dans `default` ; les écritures automatiques et la fermeture restent sans nom. Les deux writers utilisent `SqliteSessionCaptureWriter.ProductionGameVersion`. Le hook `--checkpoint-test` utilise une base isolée sous `user://test/`, même avec `--no-saves`, et vérifie la non-destruction, l'isolement des lectures, la version de production et la restauration.
- **Codecs :** la liste des codecs vient de `SessionCodecs.Build()` (`Libert.Composition`), pas de l'hôte. Un module qui ajoute un composant ajoute son codec là, sinon la première sauvegarde après l'apparition de ce composant est refusée pour toute la session.
- **Marche sur place :** pousser contre un mur joue le cycle de marche sans avancer. C'est le comportement habituel d'un jeu, mais rien ne l'a décidé explicitement.

## Sélection des slots au démarrage

Dans une fenêtre, l'hôte ouvre le panneau **Reprendre une partie** avant de créer la session. Les slots `default` et `checkpoint` sont proposés ; le champ **Identifiant d'un autre slot** permet de lire un autre identifiant existant, validé par `SaveSlotId`. Le joueur choisit ensuite **Reprendre ce slot** ou **Nouvelle partie**.

La reprise appelle `SessionResume.DecideAsync` avec le slot choisi. Si le slot est vide, si son snapshot le plus récent est illisible ou si ses métadonnées ne concordent pas, le panneau reste ouvert avec la raison : il ne retombe jamais sur une ancienne sauvegarde ou sur un autre slot. Une nouvelle partie n'est démarrée que sur demande explicite. Les hooks headless, les benchmarks et `--new-game`/`--no-saves` conservent le parcours non interactif.

Pour une capture écrite avant le socle marché, la reprise standard refuse toujours `economy.market_state_missing`. L'option explicite **`--market-legacy-init`** autorise uniquement cette reprise à créer l'entité technique, avec la demande `Dbase` et une photographie persistée des stocks personnels et familiaux ; elle refuse une partie neuve et ne modifie aucun stock. Les captures 9A sans photographie de référence restent lisibles et ne sont pas complétées automatiquement.

Ce choix concerne la **reprise**. Les écritures automatiques et la fermeture continuent d'utiliser le writer `default` sans nom ; **F5** écrit une sauvegarde manuelle nommée dans ce slot et **F6** utilise le slot `checkpoint`. `--slots-test` utilise `user://test/slots-test.db`, vérifie le vrai panneau et les refus adversariaux, et n'ouvre pas la base du joueur.

```bash
godot --headless --path godot -- --slots-test --no-saves
```

## Sauvegardes nommées et historique

Le nom est une métadonnée SQLite v5 facultative, pas une partie du payload de capture. Les anciennes lignes migrées restent sans nom et restent reprisables. Un nom est non vide, limité à **64 caractères**, sans caractère de contrôle ; deux sauvegardes peuvent porter le même nom. Le renommage vise exactement `(SnapshotId, SlotId)` et ne change pas le payload. Une reprise lancée après le renommage conserve sa décision ; si le nom change entre la liste et la relecture pendant `SessionResume.DecideAsync`, celle-ci est refusée plutôt que de reprendre une métadonnée différente.

- **F5** demande le nom d'une nouvelle sauvegarde manuelle. Annuler ou saisir un nom invalide n'écrit rien.
- **F7** affiche les sauvegardes des slots connus de l'hôte (`default`, `checkpoint`, et tout slot explicitement recherché). Choisir une ligne puis **Renommer** applique le nouveau nom ; les sauvegardes sans nom sont affichées « Sans nom ».
- Les écritures automatiques et les checkpoints restent sans nom sauf renommage explicite depuis l'historique ou appel nommé explicite. Le hook `--named-saves-test` utilise `user://test/named-saves-test.db` et exerce les vrais panneaux et le writer hôte, y compris les refus de nom vide et inter-slot, sans ouvrir la base du joueur.

```bash
godot --headless --path godot -- --named-saves-test --no-saves
godot --headless --path godot -- --named-saves-test --dynamic-world --no-saves
```

## Architecture

- `Libert.Host.csproj` - SDK `Godot.NET.Sdk/4.8.0`, références **directes** aux bibliothèques du moteur (`../src/…`) : même arbre, mêmes commits.
- `Main.cs` - crée `EntityStore` + `EntityStoreSystem` + `NeedsSystem`, démarre un `SessionCoordinator`, alimente `Update(delta)` à chaque frame Godot.
- `WorkshopSpriteSet.cs` - lit le manifeste `donnees.json` versionné avec `Godot.FileAccess`, localise `sprites/`, contrôle les empreintes, décode les WebP une seule fois et les garde en cache. Aucune texture ne remonte vers le moteur.
- `../tools/PrepareChar001Assets` - prépare la copie `res://` non importée et son inclusion dans le preset Android.
- `CharacterAvatar.cs` - empile les couches teintées, choisit la cellule de la planche (direction, image de marche) et pose les pieds de la figure sur la position du composant `Location`.
- `RoomView.cs` - la salle 3D, construite en code, qui lit la même position.
- Aucune logique métier dans ce projet : il compose et affiche, c'est tout (ARCH-003 §1).

## Validation sans éditeur (headless)

```bash
dotnet build godot/Libert.Host.csproj -c Debug
godot --headless --path godot --quit-after 300 -- --no-saves
```

Sortie attendue avec `--no-saves` : `[Libert] session … initialisée - tick 0` puis `premier tick exécuté`.

`--sprite-test` vérifie l'habillage sans écran : le manifeste est lu, l'avatar est construit depuis l'apparence du moteur, puis les huit directions et les neuf colonnes de la planche sont parcourues. Le journal doit afficher le corps, le nombre de couches et d'ombres, et la racine des sprites :

```bash
godot --headless --path godot --quit-after 120 -- --sprite-test
```

Attendu : `test sprites : corps sapiens-homme-adulte, 8 couches, 4 ombres …` puis `test sprites : 8 directions et 9 colonnes parcourues sans erreur`. Si le hook répond `aucun avatar construit`, c'est le chargement des sprites ou l'apparence qu'il faut regarder, pas le rendu.

`--social-test` exerce les commandes et leurs refus adversaires sans écran :

```bash
godot --headless --path godot --quit-after 1000 -- --new-game --no-saves --social-test
```

Attendu : `social-test : 10 vérification(s), toutes tenues`.

## Mini-jeux (F9)

**F9** ouvre l'écran des mini-jeux : onze activités 2D jouables (dont la conduite en version sans physique de véhicule), lues depuis `content/minijeux/`.
Pendant l'écran, la simulation et les déplacements sont suspendus. Commandes et intégration :
`docs/architecture/MINIJEUX-integration-godot.md`.

Test headless (sans fenêtre) :

```
Godot_v4.8-stable_mono_linux.x86_64 --headless --path godot -- --minijeux-test
```

Le test joue chaque fiche jouable avec le joueur scripté et affiche `N/N vérifications réussies`.

Test d'interface (à travers l'écran réel, à la souris et au clavier) :

```
xvfb-run -a -s "-screen 0 1280x720x24" Godot_v4.8-stable_mono_linux.x86_64 --path godot --rendering-driver opengl3 -- --minijeux-test-interface
```

Le test choisit « Nouvelle partie » dans le panneau d'emplacement, ouvre F9 par la touche, clique dans le menu, répond aux diagnostics et aux examens à la souris, puis joue les autres étapes au clavier. Il exige que chaque fiche soit réussie sans étape ratée. Il affiche `N/N vérifications réussies` et quitte avec 0 si tout passe. Il ne doit pas tourner en `--headless` : la fenêtre y fait 64×64 et l'écran ne se met pas en page.
