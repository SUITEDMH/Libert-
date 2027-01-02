# Libert-

**Projet officiel — jeu de simulation multi-univers et multi-époques**

Libert- est un jeu de simulation ambitieux, modulaire et extensible. Le joueur suit une lignée à travers des univers et des époques, dans un monde vivant où personnages, sociétés, économie, territoires et événements évoluent selon les systèmes actifs.

## État du projet

- **Phase :** prototype vertical avancé sous C# / Godot .NET : carte 2D/3D, personnage, simulation de base et sauvegardes/reprise. Le moteur complet et les systèmes sociaux avancés restent à construire.
- **Premier terrain de référence :** préhistoire.
- **Technologie principale :** C# avec Godot .NET.
- **Outils de création :** Blender et Krita.
- **Plateforme prioritaire :** Windows PC ; Android ensuite.
- **Dépôt officiel :** [SUITEDMH/Libert-](https://github.com/SUITEDMH/Libert-).
- **Direction :** collégiale.
- **Effectif humain maximal visé :** 15 collaborateurs.

Une fonctionnalité décrite dans la vision ou la documentation n'est pas réputée implémentée sans code et preuve de test correspondants.

## Principes directeurs

1. Un socle commun pour plusieurs univers et époques.
2. Architecture modulaire, testable et extensible.
3. Simulation cohérente, avec niveaux de détail adaptés aux ressources disponibles.
4. Contenus configurables pour permettre l'ajout de contenu sans programmation C# lorsque cela est raisonnable.
5. Validation humaine des changements ; les agents IA exécutent les tâches attribuées sans s'auto-valider.
6. Jeu jouable hors ligne et sauvegardes locales ; synchronisation cloud facultative.
7. Préserver la compatibilité avec les configurations modestes et mesurer les performances sur matériel réel.

## Documentation

- [Index documentaire](docs/README.md)
- [Vision et périmètre](docs/conception/VISION.md)
- [Architecture — cadrage initial](docs/architecture/ARCH-000-cadrage.md)
- [ARCH-003 — Spécification technique C#](docs/architecture/ARCH-003-specification-technique-csharp.md)
- [Décisions techniques validées](docs/decisions/ADR-0001-decisions-techniques-initiales.md)
- [Gouvernance et responsabilités](docs/gouvernance/RESPONSABILITES.md)
- [Organisation Git et contributions](CONTRIBUTING.md)
- [Feuille de route](docs/ROADMAP.md)
- [Mini-jeux : ADR-0012](docs/decisions/ADR-0012-minijeux-moteur-generique.md)

## Compiler et tester

Le SDK .NET 10 est nécessaire, même si une version plus récente est installée. Sous Windows :

```powershell
winget install Microsoft.DotNet.SDK.10
```

Depuis la racine du dépôt :

```powershell
dotnet test
dotnet test -c Release
```

Chaque PR est aussi compilée et testée par GitHub sous Windows et Linux.

## Organisation du dépôt

```text
docs/                     Documentation, architecture, décisions et gouvernance
src/Libert.Core/          Identifiants, résultats, temps simulé et événements
src/Libert.Simulation/    Systèmes, ordonnanceur, horloge et session
src/Libert.Persistence/   Sauvegardes SQLite
src/Libert.Composition/   Point de composition : captures de session vers SQLite
src/Libert.MiniJeux/        Mini-jeux : lecture des fiches, jauges, parties et récompenses (sans Godot)
prototypes/               Prototypes autonomes (mini-jeux en HTML)
tests/                    Tests automatisés, un projet par bibliothèque
.github/                  Vérification automatique des PR
```

Les dossiers `content/` (contenus configurables), `assets/` (graphismes et sons) et `tools/` (outils internes) seront créés quand ils auront un premier contenu.

## Statut des décisions

Les décisions durables sont enregistrées dans les ADR. Une proposition non validée ou une hypothèse doit être explicitement signalée comme telle. Toute modification importante doit faire l'objet d'une décision documentée.

## Licence

Aucune licence de diffusion n'est définie à ce stade. Le dépôt est privé. Ne pas réutiliser, distribuer ou publier les contenus du projet sans autorisation de leurs ayants droit.
