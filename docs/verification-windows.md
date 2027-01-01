# Vérification sous Windows

À faire une fois sur `main`, après fusion de la branche de reprise, dans l'ordre. Ce
qui est coché ici est déjà vert dans le bac à sable Linux ; ce qui ne peut l'être que
chez toi, c'est le moteur : Godot, la fenêtre, le rendu.

Référence .NET locale courante au 2026-12-30 (base publié `8a116f3`) :
**1 917 tests verts en Debug et en Release** (11 projets séquentiels), builds Godot Debug/Release
à 0/0 et campagne de hooks verte (**17/17**). Ces résultats ne cochent pas les étapes Windows
ci-dessous ; aucun run CI distant ne valide cet état de travail.

## 1. Récupérer et compiler

- [ ] depuis la racine sur `main` : `git pull --ff-only origin main`
- [ ] `git rev-parse --short HEAD` pour confirmer le commit publié
- [ ] `dotnet build Libert.sln -c Release` : aucun avertissement
- [ ] `dotnet test Libert.sln -c Release` : tout vert (référence .NET locale : 1 917 tests)
- [ ] `dotnet test Libert.sln -c Debug` : tout vert aussi (référence .NET locale : 1 917 tests)

Pour cibler les nouveaux contrats d'effets différés sans relancer toute la solution :

- [ ] `dotnet test tests/Libert.Core.Tests/Libert.Core.Tests.csproj -c Release --filter "FullyQualifiedName~DeferredActivityEffectContractTests"`
- [ ] `dotnet test tests/Libert.Robustness.Tests/Libert.Robustness.Tests.csproj -c Release --filter "FullyQualifiedName~DeferredActivityEffectAdversarialTests"`

## 2. Le jeu démarre et sauvegarde

- [ ] au premier lancement, le panneau **Reprendre une partie** s'ouvre ; choisir **Nouvelle partie**
- [ ] F5 dans Godot, saisir un nom puis valider : la sauvegarde est écrite dans `default` et le statut affiche `Origine : partie neuve`
- [ ] jouer quelques secondes, bouger le personnage, puis **fermer la fenêtre**
- [ ] le journal dit `sauvegardes : fermeture enregistrée`
- [ ] le fichier existe : `%APPDATA%\Godot\app_userdata\<projet>\saves\session.db`

## 3. La reprise

- [ ] relancer, sans argument : le panneau **Reprendre une partie** s'ouvre
- [ ] choisir le slot `default`, puis **Reprendre ce slot** ; le journal dit `reprise : slot 'default'` et `reprise : sauvegarde du ...`
- [ ] l'avis `Partie reprise, sauvegarde du ...` s'affiche puis s'efface
- [ ] le statut affiche `Origine : partie reprise`
- [ ] le personnage est **là où tu l'avais laissé**, avec les mêmes besoins
- [ ] l'apparence et la tenue sont celles de la sauvegarde, pas celles du défaut
- [ ] les PNJ errent, la pierre est là où tu l'avais laissée
- [ ] si la pierre était portée, elle reste portée par le même personnage après reprise
- [ ] bouger : le personnage répond, la colline et le camp se comportent comme avant
- [ ] si le HUD indique `Paused`, appuyer sur **Espace** fait passer la session à
      `Running` ; puis ZQSD/WASD/flèches changent la position et E fonctionne dans
      la portée de la pierre
- [ ] le déplacement se fait au clavier ; le clic de souris n'est pas un contrôle
      implémenté dans cette version

## 3 bis. Choix d'un autre slot

- [ ] avec une sauvegarde `default` et un checkpoint F6, relancer puis choisir `checkpoint` dans le panneau
- [ ] vérifier que l'avis et le journal identifient le slot `checkpoint`, sans modifier la sauvegarde `default`
- [ ] saisir un identifiant invalide ou un slot vide et vérifier le refus affiché, sans reprise d'un autre slot

## 3 ter. Sauvegardes nommées et historique

- [ ] avec F5, annuler ou saisir un nom vide : aucune nouvelle sauvegarde n'est écrite
- [ ] avec F7, choisir une ligne et **Renommer** : le nom change et le payload reste identique ; une reprise lancée après le renommage fonctionne, et une mutation entre liste et relecture est refusée
- [ ] vérifier qu'un nom dupliqué est accepté et qu'un nom de plus de 64 caractères ou contenant un contrôle est refusé
- [ ] vérifier que les sauvegardes sans nom s'affichent « Sans nom » et que les slots `default` et `checkpoint` restent distincts

## 4. Les cas de refus, sans casser le jeu

- [ ] relancer avec `--new-game` : `reprise : sauvegarde du ... ignorée (--new-game)`,
      le monde repart de zéro et le fichier de sauvegarde n'est pas effacé
- [ ] relancer avec `--no-saves` : `sauvegardes : désactivées par --no-saves`, le jeu
      tourne normalement et rien n'est écrit

## 4 bis. Les hooks de collision, qui rendent maintenant un code de sortie

- [ ] lancer avec `--collision-test`
- [ ] le journal finit par `collision : N vérification(s), toutes tenues`
- [ ] le processus sort avec le code 0 ; un échec sort avec 1, et le journal dit
      laquelle des vérifications a cédé
- [ ] les preuves couvrent : l'étape dans l'eau refusée, l'étape sur la pierre
      refusée, l'étape libre acceptée, la diagonale entre deux cases bloquées refusée
      (avec un rocher d'une case créé puis retiré), un saut de quatre cases refusé, et
      la marche qui s'arrête au bord de l'eau

Tous les hooks qui prouvent quelque chose passent maintenant par le même rapport :

| Hook | Ce qu'il vérifie | Sortie |
|---|---|---|
| `--collision-test` | eau refusée, pierre refusée, case libre acceptée, diagonale entre deux bloquées refusée, saut de quatre cases refusé, marche arrêtée au bord de l'eau | code 0 ou 1 |
| `--transition-test` | la salle s'ouvre au tick demandé, puis se ferme au tick demandé | code 0 ou 1 |
| `--appearance-test` | la tenue a des caractéristiques, deux changements les changent, la salle s'ouvre | code 0 ou 1 |
| `--economy-test` | métier assigné, stock de trois fruits, échange accepté, quantités 2 et 1 après l'échange | code 0 ou 1 |
| `--events-test` | la naissance est enregistrée, et l'abonné du journal l'a entendue | code 0 ou 1 |
| `--editor-test` | la valeur est épinglée, l'enregistrement passe les règles, la valeur est sur le disque | code 0 ou 1 |
| `--world-test` | le terrain de chaque zone, un gisement vidé qui quitte le sol, un gisement laissé qui repousse | code 0 ou 1 |
| `--resume-test` | reprise complète identique, puis restauration partielle d’une région dans un store hôte isolé avec préservation d’une entité sans rapport | code 0 ou 1 |
| `--checkpoint-test` | sauvegarde `default` intacte, checkpoints distincts dans leur slot, lectures croisées refusées, version de production et restauration | code 0 ou 1 |
| `--slots-test` | choix exact, déduplication, identifiants invalides et refus sans fallback sur une base isolée | code 0 ou 1 |
| `--named-saves-test` | F5 nommé, historique, renommage exact, payload stable et refus des noms ou slots invalides sur une base isolée | code 0 ou 1 |
| `--soak-test` | 1 000 ticks, état complet identique à chaque tick et quatre sauvegardes/restaurations répétées | code 0 ou 1 |
| `--multi-world-test` | un seul monde avancé, horloges en veille conservées et writers isolés, en modes normal et dynamique | code 0 ou 1 |
| `--carried-resume-test` | ramassage avant capture puis conservation du porteur après restauration | code 0 ou 1 |
| `--sprite-test`, `--activity-test` | avatar et sprites présents ; portée de la pierre à chaque étape | code 0 ou 1 |
| `--deferred-activity-test` | fruit via E : file, échéance, application, refus sans fallback direct et repli legacy | code 0 ou 1 |
| `--task-test` | sonde de tâches en arrière-plan | écrit son verdict dans le journal seulement, dernier hook sans rapport |

## 4 ter. La campagne sans fenêtre, en une commande

- [ ] `dotnet run --project tools/HookCampaign -c Release -- --godot <chemin vers godot.exe>`
- [ ] elle lance la collision, la transition, l'activité, l'activité différée, l'apparence, l'économie,
      les événements, l'éditeur, le monde, la reprise, le checkpoint, les slots, les sauvegardes nommées,
      la longue course, le multi-mondes et le changement de monde joueur, un par un, en mode sans fenêtre
- [ ] chaque ligne dit `campagne : <hook> OK`, et la dernière dit
      `campagne : 17 hook(s), tous verts`
- [ ] le code de sortie est 0 ; un hook en échec sort en 1 et montre les dernières
      lignes de son journal
- [ ] `--only resume` ne lance que ce hook, pour un essai rapide

Chaque hook tourne avec `--no-saves` : la campagne ne touche jamais ta partie.

## 4 ter bis. Récupération SQLite avec backup explicite

Ces étapes utilisent une **copie isolée** de la sauvegarde, jamais la base du joueur
pendant une écriture. Produire le backup avec `BackupAsync` ou avec la base fermée ;
ne pas copier directement `session.db` pendant une sauvegarde.

- [ ] Lancer Godot avec `--recovery-backup "C:\chemin\backup-sain.db"` (ou la forme
      `--recovery-backup=C:\chemin\backup-sain.db`) sur une copie corrompue et vérifier
      dans `libert-host.log` la restauration depuis ce chemin et la quarantaine
      `.session.db.corrupt-*` ; la base corrompue n'a pas été effacée.
- [ ] Vérifier qu'une sauvegarde ou un renommage ultérieur rafraîchit le backup explicite
      et qu'il reste ouvrable comme une base SQLite standalone.
- [ ] Sur une autre copie, fournir un backup absent ou invalide : le jeu continue sans
      sauvegarde, le journal affiche `persistence.automatic_recovery_failed` et le statut conserve
      `indisponible (persistence.automatic_recovery_failed)` et `la partie continue sans sauvegarde` ; aucune sauvegarde plus ancienne n'est choisie
      silencieusement.
- [ ] Vérifier qu'un échec du backup secondaire ne change pas le résultat de la sauvegarde
      principale commitée et que l'avertissement reste visible dans le journal/le statut.

## 4 ter ter. Calibration du streaming sur la machine cible

- [ ] exécuter `dotnet run --project benchmarks/Libert.Benchmarks -c Release -- --session-codecs` pour le benchmark ciblé des codecs, puis trois fois `dotnet run --project benchmarks/Libert.Benchmarks -c Release` pour les médianes de transition, de projection initiale et les allocations ;
- [ ] lancer `godot --headless --path godot -- --view-benchmark --dynamic-world --no-saves` et rapporter les médianes 2D/3D avec et sans LOD ;
- [ ] lancer en fenêtré `godot --path godot -- --view-benchmark --dynamic-world --no-saves` pour mesurer `FramePostDraw`, puis rapporter le matériel et le renderer ;
- [ ] ne pas cocher de seuil `MaxEntities`/`MaxDuration` sans une décision séparée : les mesures locales ne valident pas la machine cible et `--dynamic-world` reste opt-in.

## 4 quater. La campagne dans la CI (à confirmer)

La CI distante et les benchmarks ne sont pas validés dans cette passe. Pour le lot de codecs de session, aucun run CI distant n'est revendiqué vert ; Windows et la CI distante restent distincts des gates Linux locaux. La campagne locale de **17 hooks** reste la référence de cette revue.

## 5. La preuve automatique de la reprise

- [ ] lancer avec `--resume-test`
- [ ] le journal affiche `reprise-test : avant, <nom> en (x, y), faim ..., énergie ...`
- [ ] puis `reprise-test : après, ...` avec **exactement la même ligne**
- [ ] les lignes `reprise-test : apparence avant, ...` et `reprise-test : apparence après, ...`
      sont identiques
- [ ] la région, les bornes et les scales des zones, notamment celle du camp à `0,5`,
      sont identiques, sans recréation des zones
- [ ] les positions monde de toutes les entités localisées et `contentVersions` sont
      identiques
- [ ] si la capture contient une région, le journal montre aussi
      `restauration-région : 7 zone(s) restaurée(s), identifiants conservés et entité
      sans rapport préservée` (le nombre de zones dépend du contenu) ;
- [ ] puis `reprise-test : RÉUSSI, <nombre de vérifications>`
- [ ] le processus sort avec le code 0, ou 1 et le journal dit laquelle a cédé
- [ ] en cas d'échec, la ligne `reprise-test : ÉCHEC, ...` dit laquelle des
      comparaisons a échoué : envoie-la telle quelle

Le hook n'écrit rien dans ta base de joueur : il prend une capture en mémoire, l'écrit
dans sa propre base (`test\resume-test.db`, effacée à chaque essai) et relit par le
même code que le démarrage. Ta partie sauvegardée est intacte après un essai.

## 5 bis. Reprise d'une pierre portée

- [ ] lancer avec `--carried-resume-test --no-saves`
- [ ] le journal confirme le ramassage avant capture puis `reprise-test : RÉUSSI`
- [ ] le processus sort avec le code 0 ; un échec sort avec 1 et nomme le problème

## 5 ter. Reprise de la sauvegarde legacy du 25/12/2026

À exécuter sur le PC Windows, depuis un terminal PowerShell, après publication du
correctif. Le correctif est validé ici sous Linux ; cette étape reste à faire sur ta
configuration réelle.

```powershell
$project = 'C:\Users\BOUBA\Documents\Mohamed BAMBA\Le jeu de liberté totale\le jeu'
$godot = 'C:\Users\BOUBA\Desktop\Godot_v4.8-stable_mono_win64\Godot_v4.8-stable_mono_win64.exe'
Set-Location $project

git pull --ff-only origin main
git rev-parse --short HEAD
dotnet build Libert.sln -c Release
dotnet test Libert.sln -c Release
dotnet test Libert.sln -c Debug
dotnet build godot/Libert.Host.csproj -c Debug
dotnet build godot/Libert.Host.csproj -c Release
```

Puis les hooks et la campagne, sans toucher à ta partie :

```powershell
& $godot --headless --path (Join-Path $project 'godot') -- --resume-test --no-saves
& $godot --headless --path (Join-Path $project 'godot') -- --carried-resume-test --no-saves
& $godot --headless --path (Join-Path $project 'godot') -- --deferred-activity-test --no-saves
& $godot --headless --path (Join-Path $project 'godot') -- --resume-test --dynamic-world --no-saves
& $godot --headless --path (Join-Path $project 'godot') -- --checkpoint-test --dynamic-world --no-saves
dotnet run --project tools/HookCampaign -c Release -- --godot $godot
```

Fais une copie de sécurité de la base avant d'ouvrir le jeu avec ta vraie sauvegarde :

```powershell
$save = Join-Path $env:APPDATA 'Godot\app_userdata\Libert Host\saves\session.db'
if (-not (Test-Path -LiteralPath $save)) { throw "Sauvegarde introuvable : $save" }
$backup = "$save.legacy-20261225-$([DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss')).bak"
Copy-Item -LiteralPath $save -Destination $backup -ErrorAction Stop
& $godot --path (Join-Path $project 'godot')
```

Résultat attendu :

- [ ] le journal montre `reprise de la session a18e66d5-f48b-41ad-9a4a-f391315d8941` ;
- [ ] aucun échec `scheduler.restore_missing_system` pour `ai.health` ;
- [ ] le statut indique `Origine : partie reprise`, pas `partie neuve` ;
- [ ] le personnage et le monde restaurés sont visibles et la santé continue d'évoluer ;
- [ ] la fermeture écrit une nouvelle sauvegarde sans effacer la copie de sécurité.

Si le démarrage échoue, ne relance pas avec `--new-game` pour contourner le refus :
releve le code et le message (`scheduler.restore_missing_system` ou une autre cause)
et joins le journal complet. Une capture moderne incomplète doit continuer à être
refusée.

## 6. L'éditeur de contenu

- [ ] `C` dans le jeu : le panneau s'ouvre, la liste est triée par catégorie puis par
      nom, chaque ligne porte son nombre de réglages
- [ ] choisir un objet : ses couleurs sont des curseurs avec un aperçu, ses nombres
      des champs bornés avec leur unité, chaque réglage a une phrase qui l'explique
- [ ] taper `meteo` dans la recherche trouve `Météo` (sans accent)
- [ ] changer une valeur, `Enregistrer` : `Enregistré. Le jeu utilisera ces valeurs au
      prochain démarrage.`
- [ ] `Nouvel élément`, taper `Bois`, catégorie `Objet` : la ligne
      `identifiant : prehistoire.item.bois` s'affiche avant tout clic, puis `Créer`
- [ ] `Dupliquer` sur cet objet : il apparaît en `bois_2`, nommé `Bois 2`
- [ ] `Supprimer` deux fois sur un objet utilisé ailleurs : la phrase dit qu'il est
      encore utilisé, et rien n'est supprimé
- [ ] la ligne `Utilisé par : ...` sous le nom de l'élément affiché

## 7. La capture du panneau, pour que je voie le rendu

- [ ] lancer avec `--editor-shot`
- [ ] le journal affiche `éditeur : capture écrite dans <chemin complet>`
- [ ] déposer ce PNG dans l'espace de travail, il sera relu et corrigé

## Ce qu'il faut me rapporter

Le journal complet en cas d'échec (les lignes `reprise-test :`), et le PNG du panneau.
Le reste, tu peux le résumer en une phrase par étape.
