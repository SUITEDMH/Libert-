# Intégration des mini-jeux dans l'hôte Godot

**Version :** 1.0\
**Statut :** Proposé, non validé humainement\
**Date :** 2027-01-02\
**Dépendances :** ADR-0012, ADR-0001 (Godot 4.8 .NET, .NET 10), ADR-0009 (activités)\
**Document parent :** ADR-0012 : mini-jeux, moteur générique

## 1. Vue d'ensemble

| Élément | Emplacement | Rôle |
|---|---|---|
| Règles pures | `src/Libert.MiniJeux/` | lecture des fiches, jauges, séquences, parties, récompenses. Aucune dépendance à Godot. |
| Fiches | `godot/content/minijeux/*.json` | 12 fiches versionnées (11 jouables, dont la conduite en version 2D sans physique de véhicule ; 1 activité 3D en attente : l'exploration). |
| Écran | `godot/MiniJeux/MiniJeuxOverlay.cs`, `MiniJeuZone.cs` | menu, affichage, saisie. Il lit le moteur, il ne porte aucune règle. |
| Scène | `godot/scenes/main.tscn` (nœud `MiniJeuxOverlay`) | écran ajouté comme dernier enfant, donc dessiné au-dessus. |
| Tests unitaires | `tests/Libert.MiniJeux.Tests/` | 41 tests xUnit, inclus dans `Libert.sln`. |
| Test headless | `godot/ --minijeux-test` | exécution réelle dans Godot 4.8 (voir §6). |
| Test d'interface | `godot/ --minijeux-test-interface` sous `xvfb-run` (pas `--headless`) | clics et touches à travers l'écran F9, 11 fiches jouables, diagnostics et examens à la souris. |
| Prototype web | `prototypes/minijeux_web/prototype_minijeux.html` | démonstration autonome, sans Godot. |

Cette séparation suit les principes directeurs du README (évolutivité par configuration) et le
découpage du dépôt : règles dans `src/`, rendu dans `godot/`.

## 2. Ouvrir l'écran

- Lancer l'hôte (F5 dans l'éditeur Godot 4.8 .NET, ou `Libert.Host`).
- **F9** ouvre et ferme l'écran des mini-jeux.
- Pendant l'écran, la simulation et les déplacements du monde sont suspendus, comme pour le
  panneau des mondes (F8).

Commandes :

| Action | Touche |
|---|---|
| Valider une étape | Espace, Entrée ou clic gauche |
| Maintenir une tension | maintenir Espace, Entrée ou clic gauche |
| Séquence de gestes | flèches ou Z Q S D / W A S D |
| Choix (diagnostic, examens) | chiffres 1 à 9 ou clic sur le bouton |
| Retour au menu | Échap |
| Fermer l'écran | F9, ou Échap depuis le menu |

## 3. Brancher une partie depuis le monde

L'écran expose deux points d'entrée publics :

```csharp
// Le nœud est MiniJeuxOverlay (godot/MiniJeux). Graine fixée pour un déroulé reproductible.
overlay.Ouvrir();
overlay.DemarrerPartie("fabrication_cuisine", graine: 7);
```

Le moteur, lui, s'utilise sans Godot :

```csharp
var definition = MiniJeuLecteur.Lire(texteJson);          // refuse tout contenu invalide
var partie = new MiniJeuPartie(definition, new Random(graine));
partie.Demarrer();
// partie.Avancer(dt), partie.Valider(), partie.Direction("haut"), partie.Choisir(i), ...
MiniJeuResultat resultat = partie.Resultat();              // quand Etat == Terminee
```

Le résultat (`MiniJeuResultat`) porte `Qualite`, `Reussite`, `Temps`, `Fatigue`,
`Reputation`, `Revenus`, `Objets` et `Competences`. Le monde applique ces valeurs lui-même :
le framework n'écrit jamais dans la sauvegarde.

**Limite actuelle** : l'écran n'est pas encore appelé par le gameplay (PNJ, métier). Le lien
vers les métiers et la sauvegarde relève d'une étape suivante, qui passe par une décision
d'architecture (voir ADR-0012, §6).

## 4. Ajouter une fiche

1. Créer `godot/content/minijeux/<identifiant>.json`.
2. Renseigner `version` (entier, 1) et `date` (AAAA-MM-JJ) : le lecteur refuse tout le reste
   par défaut.
3. Utiliser les types d'étapes reconnus : `preparation`, `precision`, `sequence`,
   `observation` (avec `mode` : `lecture`, `reaction` ou `tension`), `diagnostic`, `examens`.
4. Lancer les tests (`dotnet test`) : la fiche est lue et jouée par le joueur scripté.

Un champ inconnu, un type inconnu, une version supérieure à 1 ou une bonne réponse absente des
options font échouer la lecture avec un code stable (`minijeu.*`).

## 5. Export

Le preset Android (`godot/export_presets.cfg`) porte le filtre `content/*.json` en plus de
`assets/characters/CHAR-001/*`. Ce filtre est explicite, mais **il n'est pas la cause de la
présence des fiches dans le paquet** : un export Linux témoin, sans ce filtre, embarque aussi
les 12 fiches et les contenus existants (`prehistoire.json`, `neolithique.json`, etc.). La cause
exacte n'a pas été établie.

Vérifications d'export réalisées (Linux x86_64, Godot 4.8 mono, paquet embarqué) :

- avec le filtre : exécutable produit, 76 fichiers dans le paquet dont 12 fiches
  `content/minijeux/*.json`, test `--minijeux-test` passé 16/16 ;
- témoin sans le filtre : même résultat, 16/16. Le test ne distingue donc pas les deux cas.

**Export Android non vérifié.** Godot 4.8 annonce le support C# sur Android comme
expérimental, avec un runtime Mono de type linux-bionic. Les développeurs de Godot indiquent
.NET 9 pour Android. Le projet cible .NET 10 : ce point reste à tester avant toute promesse
de livraison mobile.

## 6. Vérifications réalisées

| Vérification | Résultat |
|---|---|
| `dotnet build Libert.sln` (Debug) | 0 erreur, 0 avertissement |
| `dotnet test Libert.sln` | 1 971 tests, 0 échec (dont 41 mini-jeux) |
| `dotnet build godot/Libert.Host.csproj` | 0 erreur, 0 avertissement |
| Godot 4.8 mono headless, `--minijeux-test` | 16/16 vérifications : 12 fiches lues, 10 jouables gagnées par le joueur scripté, fiche 3D refusée, ouverture et fermeture de l'écran |
| Export Linux x86_64 (Godot 4.8 mono, paquet embarqué), test `--minijeux-test` lancé sous écran virtuel | 16/16 ; témoin sans filtre JSON : 16/16 aussi (voir §5) |
| Campagne de hooks (`tools/HookCampaign`, Godot 4.8 headless) | 17 hooks sur 17 verts, dont collision, transition, reprise, sauvegardes, multi-mondes |

Non vérifié : affichage réel et ergonomie (aucun écran n'est disponible dans la sandbox),
export Android, Windows, CI distante, et validation humaine.

## 7. Contraintes du dépôt respectées

- Identifiants de code en anglais, textes de jeu et documents en français.
- Aucun tiret cadratin dans les textes, commentaires et messages.
- Avertissements traités comme erreurs (`Directory.Build.props`) : la bibliothèque et l'hôte
  compilent sans avertissement.
- Aucune dépendance ajoutée hors du SDK (System.Text.Json est fourni avec .NET).
- Aucune modification du catalogue de contenus partagé (`src/Libert.Content`) : les fiches
  ont leur propre lecteur. Leur intégration au catalogue relève d'une décision de
  l'architecte (ADR-0012).
