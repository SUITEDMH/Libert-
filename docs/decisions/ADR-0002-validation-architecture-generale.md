# ADR-0002 — Validation de l'architecture générale initiale

**Statut :** Validé  
**Date :** 2026-12-22  
**Document associé :** ARCH-001 — Architecture générale du moteur Libert-  
**Décisionnaire :** porteur du projet, dans le cadre de la gouvernance collégiale définie

## Contexte

ARCH-001 a été proposé afin de traduire la vision du projet et les décisions techniques initiales en frontières de modules, couches, contrats de communication, services, cycle de simulation et première tranche verticale réalisable.

Le porteur du projet a explicitement validé les huit décisions de la section 17 d'ARCH-001.

## Décisions validées

1. **Découpage initial des projets C# :** adopter les projets de départ décrits en section 5.1. Au premier jalon, Economy, Society et Gameplay restent regroupés dans `Libert.GameSystems`. Leur séparation ultérieure nécessitera une justification technique.
2. **Composition des services :** commencer par une composition manuelle explicite, sans framework d'injection de dépendances.
3. **Ordonnancement :** adopter un tick logique organisé en phases, avec des fréquences et budgets de travail adaptés à chaque système.
4. **Événements :** utiliser un dispatcher interne typé, avec ordre de traitement explicite et journalisation des événements importants.
5. **Persistance :** retenir SQLite comme stockage structuré principal, avec écritures transactionnelles, sauvegardes distinctes et migrations versionnées.
6. **Contenus :** retenir JSON avec schémas versionnés et validation ; les fichiers de contenu ne peuvent pas exécuter de code arbitraire.
7. **Point d'entrée :** faire de `Libert.Godot` le point d'entrée, de composition et d'adaptation de la présentation.
8. **Première vertical slice :** réaliser une tranche technique comprenant session, horloge, personnage simple, zone de monde, vue 2D, transition vers une petite scène 3D, puis sauvegarde et rechargement.

## Portée et limites

Cette validation adopte l'architecture générale et les huit décisions ci-dessus comme référence pour la conception détaillée. Elle ne signifie pas que les fonctionnalités du jeu sont implémentées, ni que la solution C# a déjà été créée ou testée.

Les contrats C# précis, schémas de données, règles détaillées de tick, politiques de concurrence, migrations et critères mesurables de la vertical slice restent à spécifier et vérifier par tests.

Toute évolution majeure de ces décisions doit être documentée dans un nouvel ADR ou par remplacement explicite de celui-ci.

## Conséquences

- ARCH-001 devient la référence d'architecture générale validée.
- La prochaine étape est de détailler les contrats et dépendances de `Libert.Core` et `Libert.Simulation`.
- La création de la solution et des projets intervient après cette conception de contrats, avec compilation et tests automatisés dès le départ.

## Historique

- 2026-12-22 : validation explicite des huit décisions d'ARCH-001 par le porteur du projet.
