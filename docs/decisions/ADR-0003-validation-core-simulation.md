# ADR-0003 — Validation de la spécification Core et Simulation

**Statut :** Validé  
**Date :** 2026-12-22  
**Document associé :** ARCH-002 — Spécification du Core et du système de simulation  
**Décisionnaire :** porteur du projet, dans le cadre de la gouvernance définie

## Contexte

ARCH-002 a été rédigé pour préciser les contrats du socle commun et de l'ordonnanceur de simulation. Le porteur du projet a explicitement approuvé les dix décisions proposées, sans modification ni précision complémentaire.

## Décisions validées

1. **Identifiants :** utiliser des GUID stables pour les entités persistantes et des clés textuelles versionnées pour les contenus.
2. **Résultats :** utiliser des résultats explicites pour les échecs attendus ; réserver les exceptions aux défaillances inattendues.
3. **Temps :** séparer le compteur monotone du temps simulé du calendrier propre à chaque univers et époque.
4. **Événements :** utiliser des événements typés, immuables et traçables.
5. **Dispatcher :** commencer avec un dispatcher interne synchrone dont l'ordre de traitement est explicite.
6. **Systèmes :** chaque système déclare ses dépendances, phases, fréquences, priorités et budgets.
7. **Ordonnanceur :** exécuter séquentiellement par défaut ; n'introduire le parallélisme que de manière contrôlée et mesurée.
8. **Cycle de vie :** gérer explicitement l'initialisation, l'activation, la désactivation, les erreurs et l'arrêt des systèmes, avec isolation des défaillances lorsque possible.
9. **Aléatoire :** injecter des générateurs contrôlés et séparés par système ou domaine.
10. **Première implémentation :** construire Core et Simulation comme bibliothèques .NET indépendantes de Godot.

## Portée et limites

Cette validation adopte les dix décisions comme référence pour la conception détaillée et le prototype. Elle ne signifie pas que les contrats C# sont déjà implémentés, compilés ou testés.

Les signatures exactes, les unités de temps, les représentations des budgets, les stratégies de persistance des événements et les politiques de reprise seront confirmées par des prototypes compilables et des tests.

## Conséquences

- ARCH-002 devient la référence validée pour les principes et contrats du Core et de Simulation.
- La prochaine étape est de produire une spécification C# concise et cohérente avec ARCH-001.
- La création des bibliothèques et des tests commencera après cette spécification.
- Toute modification incompatible de ces décisions devra être documentée par un nouvel ADR.

## Historique

- 2026-12-22 : validation explicite des dix décisions d'ARCH-002, sans modification.
