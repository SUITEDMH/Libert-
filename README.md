# Libert-

**Projet officiel — jeu de simulation multi-univers et multi-époques**

Libert- est un jeu de simulation ambitieux, modulaire et extensible. Le joueur suit une lignée à travers des univers et des époques, dans un monde vivant où personnages, sociétés, économie, territoires et événements évoluent selon les systèmes actifs.

## État du projet

- **Phase :** cadrage et architecture détaillée.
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

## Organisation du dépôt

```text
docs/           Documentation, architecture, décisions et gouvernance
src/            Code source C# et projets Godot
content/        Contenus configurables du jeu
assets/         Ressources graphiques, audio et autres médias
tests/          Tests automatisés
tools/          Outils internes et scripts de production
.github/        Workflows, modèles et automatisations GitHub
```

Les répertoires de code et de contenu seront enrichis au fur et à mesure de la validation de l'architecture détaillée.

## Statut des décisions

Les décisions durables sont enregistrées dans les ADR. Une proposition non validée ou une hypothèse doit être explicitement signalée comme telle. Toute modification importante doit faire l'objet d'une décision documentée.

## Licence

Aucune licence de diffusion n'est définie à ce stade. Le dépôt est privé. Ne pas réutiliser, distribuer ou publier les contenus du projet sans autorisation de leurs ayants droit.
