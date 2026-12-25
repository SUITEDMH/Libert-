# Vérification sous Windows

Commit à valider : **a5de019** (le parent de celui qui suit, puisque la doc fait partie
de la poussée ; `git log --oneline -1` donne la tête réelle). À mettre à jour à chaque
poussée.

À faire une fois sur la branche `feature/char001-sprites-committed`, dans l'ordre. Ce
qui est coché ici est déjà vert dans le bac à sable Linux ; ce qui ne peut l'être que
chez toi, c'est le moteur : Godot, la fenêtre, le rendu.

## 1. Récupérer et compiler

- [ ] `git pull` sur `feature/char001-sprites-committed`
- [ ] `dotnet build Libert.sln -c Release` : aucun avertissement
- [ ] `dotnet test Libert.sln -c Release` : tout vert (992 tests au dernier passage)
- [ ] `dotnet test Libert.sln -c Debug` : tout vert aussi

## 2. Le jeu démarre et sauvegarde

- [ ] F5 dans Godot, le statut affiche `Origine : partie neuve`
- [ ] jouer quelques secondes, bouger le personnage, puis **fermer la fenêtre**
- [ ] le journal dit `sauvegardes : fermeture enregistrée`
- [ ] le fichier existe : `%APPDATA%\Godot\app_userdata\<projet>\saves\session.db`

## 3. La reprise

- [ ] relancer, sans argument : le journal dit `reprise : sauvegarde du ...`
- [ ] l'avis `Partie reprise, sauvegarde du ...` s'affiche puis s'efface
- [ ] le statut affiche `Origine : partie reprise`
- [ ] le personnage est **là où tu l'avais laissé**, avec les mêmes besoins
- [ ] les PNJ errent, la pierre est là où tu l'avais laissée
- [ ] bouger : le personnage répond, la colline et le camp se comportent comme avant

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
| `--resume-test` | personnage, besoins, camp, horloge, tick et PNJ identiques après restauration | code 0 ou 1 |
| `--sprite-test`, `--activity-test` | avatar et sprites présents ; portée de la pierre à chaque étape | reporté au code de sortie commun |
| `--task-test` | sonde de tâches en arrière-plan | écrit son verdict dans le journal seulement, dernier hook sans rapport |

## 4 ter. La campagne sans fenêtre, en une commande

- [ ] `dotnet run --project tools/HookCampaign -c Release -- --godot <chemin vers godot.exe>`
- [ ] elle lance la collision, la transition, l'apparence, l'économie, les événements,
      l'éditeur, le monde et la reprise, un par un, en mode sans fenêtre
- [ ] chaque ligne dit `campagne : <hook> OK`, et la dernière dit
      `campagne : 8 hook(s), tous verts`
- [ ] le code de sortie est 0 ; un hook en échec sort en 1 et montre les dernières
      lignes de son journal
- [ ] `--only resume` ne lance que ce hook, pour un essai rapide

Chaque hook tourne avec `--no-saves` : la campagne ne touche jamais ta partie.

## 4 quater. La campagne dans la CI (facultatif, déclenchement manuel)

- [ ] depuis l'onglet Actions, lancer le workflow « Campagne de hooks » à la main
- [ ] il télécharge Godot, compile l'hôte, et lance les sept hooks sans fenêtre
- [ ] s'il est vert une première fois, on peut le brancher sur les Pull Requests en
      ajoutant `pull_request:` sous `on:` dans `.github/workflows/godot-hooks.yml`

Il est en déclenchement manuel parce qu'il n'a jamais pu être exécuté là où il a été
écrit : le brancher sur la CI avant de l'avoir vu vert une fois bloquerait des Pull
Requests pour un fichier non éprouvé.

## 5. La preuve automatique de la reprise

- [ ] lancer avec `--resume-test`
- [ ] le journal affiche `reprise-test : avant, <nom> en (x, y), faim ..., énergie ...`
- [ ] puis `reprise-test : après, ...` avec **exactement la même ligne**
- [ ] puis `reprise-test : RÉUSSI, <nombre de vérifications>`
- [ ] le processus sort avec le code 0, ou 1 et le journal dit laquelle a cédé
- [ ] en cas d'échec, la ligne `reprise-test : ÉCHEC, ...` dit laquelle des
      comparaisons a échoué : envoie-la telle quelle

Le hook n'écrit rien dans ta base de joueur : il prend une capture en mémoire, l'écrit
dans sa propre base (`test\resume-test.db`, effacée à chaque essai) et relit par le
même code que le démarrage. Ta partie sauvegardée est intacte après un essai.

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
